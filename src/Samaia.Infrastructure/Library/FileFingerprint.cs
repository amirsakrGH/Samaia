using System.Security.Cryptography;

namespace Samaia.Infrastructure.Library;

/// <summary>Stable content identity for resume positions: SHA-256 of size + first/last 64 KiB. Survives renames and moves.</summary>
public static class FileFingerprint
{
    const int Chunk = 64 * 1024;

    public static string Compute(string path)
    {
        using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, Chunk, FileOptions.SequentialScan);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> size = stackalloc byte[8];
        BitConverter.TryWriteBytes(size, s.Length);
        hash.AppendData(size);
        var buf = new byte[Chunk];
        hash.AppendData(buf, 0, s.ReadAtLeast(buf, Chunk, throwOnEndOfStream: false));
        if (s.Length > Chunk)
        {
            s.Position = Math.Max(Chunk, s.Length - Chunk);
            hash.AppendData(buf, 0, s.ReadAtLeast(buf, Chunk, throwOnEndOfStream: false));
        }
        return Convert.ToHexString(hash.GetHashAndReset(), 0, 16);
    }
}
