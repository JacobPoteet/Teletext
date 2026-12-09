namespace Teletext.Core.Writing;

/// <summary>
/// The only file calls that change a library. Kept this small so every write Teletext makes can
/// be read in one place and faked in tests.
/// </summary>
public interface ISubtitleFileSystem
{
    bool Exists(string path);

    byte[] ReadAllBytes(string path);

    /// <summary>Creates <paramref name="path"/>, failing if it exists.</summary>
    void CreateNew(string path, byte[] bytes);

    /// <summary>Renames a file, failing if <paramref name="to"/> exists.</summary>
    void Move(string from, string to);

    void Delete(string path);
}

public sealed class PhysicalSubtitleFileSystem : ISubtitleFileSystem
{
    public bool Exists(string path) => File.Exists(path);

    public byte[] ReadAllBytes(string path) => File.ReadAllBytes(path);

    public void CreateNew(string path, byte[] bytes)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.Write(bytes);
        stream.Flush(flushToDisk: true);
    }

    public void Move(string from, string to) => File.Move(from, to, overwrite: false);

    public void Delete(string path) => File.Delete(path);
}
