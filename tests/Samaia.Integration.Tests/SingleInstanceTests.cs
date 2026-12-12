using System.Collections.Concurrent;
using Samaia.Core.Ipc;
using Samaia.Platform.Windows.IPC;

namespace Samaia.Integration.Tests;

public class SingleInstanceTests
{
    [Fact]
    public async Task Second_instance_forwards_paths_to_primary()
    {
        string id = "SamaiaTest" + Guid.NewGuid().ToString("N");
        using var primary = new SingleInstance(id);
        Assert.True(primary.IsPrimary);
        var received = new BlockingCollection<IpcMessage>();
        primary.StartServer(received.Add);

        // Mutex ownership is per thread; a second instance in another process is simulated by another thread.
        var result = await Task.Factory.StartNew(async () =>
        {
            using var secondary = new SingleInstance(id);
            Assert.False(secondary.IsPrimary);
            return await secondary.SendToPrimaryAsync(new IpcMessage(IpcCommand.Open, [@"C:\a.mp3", @"C:\ب.flac"]), TimeSpan.FromSeconds(3));
        }, TestContext.Current.CancellationToken, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();

        Assert.True(result);
        Assert.True(received.TryTake(out var msg, 3000, TestContext.Current.CancellationToken));
        Assert.Equal(IpcCommand.Open, msg.Command);
        Assert.Equal([@"C:\a.mp3", @"C:\ب.flac"], msg.Paths);

        // Server keeps serving after the first client.
        var again = await Task.Run(async () =>
        {
            using var s = new SingleInstance(id);
            return await s.SendToPrimaryAsync(new IpcMessage(IpcCommand.Activate, []), TimeSpan.FromSeconds(3));
        }, TestContext.Current.CancellationToken);
        Assert.True(again);
        Assert.True(received.TryTake(out var msg2, 3000, TestContext.Current.CancellationToken));
        Assert.Equal(IpcCommand.Activate, msg2.Command);
    }

    [Fact]
    public async Task Send_fails_cleanly_when_no_primary_is_listening()
    {
        string id = "SamaiaTest" + Guid.NewGuid().ToString("N");
        using var lone = new SingleInstance(id);
        Assert.False(await lone.SendToPrimaryAsync(new IpcMessage(IpcCommand.Activate, []), TimeSpan.FromMilliseconds(600)));
    }
}
