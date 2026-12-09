using System.Buffers.Binary;
using System.Globalization;

namespace Teletext.Core.Providers;

/// <summary>
/// The OpenSubtitles hash: the file's size plus the sum of the 64-bit little-endian words in its
/// first and last 64 KiB, as 16 hex digits. It reads 128 KiB, so it is cheap even on a share.
/// A re-encoded file gets a new hash, so ShrinkRay's output never matches its original's.
/// </summary>
public static class MovieHash
{
    private const int Chunk = 64 * 1024;

    public static string Compute(Stream stream)
    {
        var length = stream.Length;
        if (length < Chunk)
        {
            throw new ArgumentException("The file is smaller than 64 KiB", nameof(stream));
        }

        var hash = unchecked((ulong)length);
        var buffer = new byte[Chunk];
        stream.Position = 0;
        stream.ReadExactly(buffer);
        hash = unchecked(hash + Sum(buffer));
        stream.Position = length - Chunk;
        stream.ReadExactly(buffer);
        hash = unchecked(hash + Sum(buffer));
        return hash.ToString("x16", CultureInfo.InvariantCulture);
    }

    /// <summary>The hash of a file, or null when it cannot be read.</summary>
    public static string? TryCompute(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096, FileOptions.RandomAccess);
            return Compute(stream);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private static ulong Sum(ReadOnlySpan<byte> bytes)
    {
        ulong sum = 0;
        for (var i = 0; i < bytes.Length; i += 8)
        {
            sum = unchecked(sum + BinaryPrimitives.ReadUInt64LittleEndian(bytes[i..]));
        }

        return sum;
    }
}
