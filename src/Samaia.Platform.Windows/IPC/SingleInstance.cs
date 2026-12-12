using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using Samaia.Core.Ipc;

namespace Samaia.Platform.Windows.IPC;

/// <summary>
/// One interactive instance per user and session. A session-local mutex elects the primary; secondaries forward
/// their arguments over a named pipe whose ACL admits only the current user, created with FirstPipeInstance
/// (no squatting) and connected with CurrentUserOnly (client verifies the server's owner).
/// </summary>
public sealed class SingleInstance : IDisposable
{
    readonly Mutex _mutex;
    readonly string _pipeName;
    CancellationTokenSource? _serverCts;
    Task? _server;

    public bool IsPrimary { get; }

    /// <param name="appId">Override for tests; production uses "Samaia".</param>
    public SingleInstance(string appId = "Samaia")
    {
        string sid = WindowsIdentity.GetCurrent().User?.Value ?? "unknown";
        int session = Process.GetCurrentProcess().SessionId;
        _pipeName = $"{appId}.{sid}.{session}";
        _mutex = new Mutex(initiallyOwned: false, $@"Local\{appId}.{sid}");
        try { IsPrimary = _mutex.WaitOne(0); }
        catch (AbandonedMutexException) { IsPrimary = true; } // previous primary crashed: we take over
    }

    /// <summary>Primary: accepts messages until disposed. <paramref name="onMessage"/> runs on a thread-pool thread.</summary>
    public void StartServer(Action<IpcMessage> onMessage)
    {
        if (!IsPrimary) throw new InvalidOperationException("Only the primary instance hosts the server.");
        _serverCts = new CancellationTokenSource();
        var ct = _serverCts.Token;
        _server = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await using var pipe = CreateServerPipe();
                    await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false);
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeout.CancelAfter(TimeSpan.FromSeconds(5)); // a client may not hold the pipe hostage
                    if (await IpcMessage.ReadAsync(pipe, timeout.Token).ConfigureAwait(false) is { } msg) onMessage(msg);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
                catch (Exception e) when (e is IOException or OperationCanceledException or UnauthorizedAccessException)
                {
                    await Task.Delay(200, CancellationToken.None).ConfigureAwait(false); // broken client or name collision: keep serving
                }
            }
        }, ct);
    }

    NamedPipeServerStream CreateServerPipe()
    {
        var security = new PipeSecurity();
        var user = WindowsIdentity.GetCurrent().User!;
        security.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.ReadWrite | PipeAccessRights.CreateNewInstance, AccessControlType.Allow));
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        return NamedPipeServerStreamAcl.Create(_pipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, 0, 0, security);
    }

    /// <summary>Secondary: hands the message to the primary. Retries briefly to cover the primary's startup.</summary>
    public async Task<bool> SendToPrimaryAsync(IpcMessage message, TimeSpan timeout)
    {
        var bytes = message.Serialize();
        Interop.NativeMethods.AllowSetForegroundWindow(Interop.NativeMethods.ASFW_ANY); // lets the primary come to the front
        var deadline = Stopwatch.StartNew();
        while (deadline.Elapsed < timeout)
        {
            try
            {
                await using var pipe = new NamedPipeClientStream(".", _pipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
                await pipe.ConnectAsync(500).ConfigureAwait(false);
                await pipe.WriteAsync(bytes).ConfigureAwait(false);
                await pipe.FlushAsync().ConfigureAwait(false);
                return true;
            }
            catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException)
            {
                await Task.Delay(100).ConfigureAwait(false);
            }
        }
        return false;
    }

    public void Dispose()
    {
        _serverCts?.Cancel();
        try { _server?.Wait(1000); } catch (AggregateException) { }
        if (IsPrimary) { try { _mutex.ReleaseMutex(); } catch (ApplicationException) { } }
        _mutex.Dispose();
    }
}
