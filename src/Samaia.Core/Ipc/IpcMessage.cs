using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using Samaia.Core.Library;

namespace Samaia.Core.Ipc;

public enum IpcCommand { Activate, Open }

/// <summary>
/// Second-instance → primary message. Wire format: int32 little-endian length + UTF-8 JSON
/// {"v":1,"cmd":"open","paths":[...]}. Payloads are data only: the command set is closed and every path is validated.
/// </summary>
public sealed record IpcMessage(IpcCommand Command, IReadOnlyList<string> Paths)
{
    public const int Version = 1;
    public const int MaxBytes = 64 * 1024;
    public const int MaxPaths = 500;

    /// <summary>
    /// Splits an Open into as many messages as needed so each fits <see cref="MaxBytes"/> and <see cref="MaxPaths"/>
    /// (Arabic paths are escaped to 6 bytes per letter). A path too long to fit any message is dropped.
    /// </summary>
    public static IEnumerable<IpcMessage> Batches(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) { yield return new IpcMessage(IpcCommand.Activate, []); yield break; }
        const int Envelope = 64; // {"v":1,"cmd":"open","paths":[]} plus slack
        var batch = new List<string>();
        int size = Envelope;
        foreach (var p in paths)
        {
            int cost = JsonEncodedText.Encode(p).EncodedUtf8Bytes.Length + 3; // quotes + comma
            if (Envelope + cost > MaxBytes) continue;
            if (batch.Count == MaxPaths || size + cost > MaxBytes)
            {
                yield return new IpcMessage(IpcCommand.Open, batch);
                batch = [];
                size = Envelope;
            }
            batch.Add(p);
            size += cost;
        }
        if (batch.Count > 0) yield return new IpcMessage(IpcCommand.Open, batch);
    }

    public byte[] Serialize()
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(new Wire(Version, Command == IpcCommand.Open ? "open" : "activate", [.. Paths]));
        if (json.Length > MaxBytes) throw new InvalidOperationException("IPC message too large.");
        var buf = new byte[4 + json.Length];
        BinaryPrimitives.WriteInt32LittleEndian(buf, json.Length);
        json.CopyTo(buf, 4);
        return buf;
    }

    /// <summary>Parses a JSON body (without length prefix). Returns null for anything malformed; invalid paths are dropped.</summary>
    public static IpcMessage? Parse(ReadOnlySpan<byte> json)
    {
        if (json.Length is 0 or > MaxBytes) return null;
        try
        {
            var w = JsonSerializer.Deserialize<Wire>(json);
            if (w is null || w.v != Version) return null;
            var cmd = w.cmd switch { "open" => IpcCommand.Open, "activate" => IpcCommand.Activate, _ => (IpcCommand?)null };
            if (cmd is null) return null;
            var paths = new List<string>();
            foreach (var p in w.paths ?? [])
            {
                if (paths.Count >= MaxPaths) break;
                if (PathValidator.TryNormalizeAudioFile(p, out var full)) paths.Add(full);
            }
            return new IpcMessage(cmd.Value, paths);
        }
        catch (JsonException) { return null; }
        catch (DecoderFallbackException) { return null; }
    }

    /// <summary>Reads one length-prefixed message from a stream (bounded; never trusts the declared length).</summary>
    public static async Task<IpcMessage?> ReadAsync(Stream s, CancellationToken ct)
    {
        var len = new byte[4];
        if (await s.ReadAtLeastAsync(len, 4, throwOnEndOfStream: false, ct).ConfigureAwait(false) < 4) return null;
        int n = BinaryPrimitives.ReadInt32LittleEndian(len);
        if (n <= 0 || n > MaxBytes) return null;
        var body = new byte[n];
        if (await s.ReadAtLeastAsync(body, n, throwOnEndOfStream: false, ct).ConfigureAwait(false) < n) return null;
        return Parse(body);
    }

#pragma warning disable IDE1006 // wire names
    sealed record Wire(int v, string? cmd, string[]? paths);
#pragma warning restore IDE1006
}

public static class PathValidator
{
    /// <summary>Accepts only fully qualified local/UNC paths to supported audio files. Device and \\?\ paths are rejected.</summary>
    public static bool TryNormalizeAudioFile(string? raw, out string full)
    {
        full = "";
        if (string.IsNullOrWhiteSpace(raw) || raw.Length > 32_000 || raw.Contains('\0')) return false;
        if (raw.StartsWith(@"\\.\", StringComparison.Ordinal) || raw.StartsWith(@"\\?\", StringComparison.Ordinal)) return false;
        if (!Path.IsPathFullyQualified(raw)) return false;
        try { full = Path.GetFullPath(raw); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
        return AudioFormats.IsSupported(full);
    }
}
