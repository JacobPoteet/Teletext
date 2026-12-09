using Teletext.Core.Writing;

namespace Teletext.Core.Tests.Writing;

internal sealed class FakeSubtitleFiles : ISubtitleFileSystem
{
    public Dictionary<string, byte[]> Files { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<string> Calls { get; } = [];

    public bool Exists(string path) => Files.ContainsKey(path);

    public byte[] ReadAllBytes(string path) => Files[path];

    public void CreateNew(string path, byte[] bytes)
    {
        Calls.Add("create " + path);
        if (!Files.TryAdd(path, bytes))
        {
            throw new IOException("exists: " + path);
        }
    }

    public void Move(string from, string to)
    {
        Calls.Add($"move {from} -> {to}");
        if (Files.ContainsKey(to))
        {
            throw new IOException("exists: " + to);
        }

        Files[to] = Files[from];
        Files.Remove(from);
    }

    public void Delete(string path)
    {
        Calls.Add("delete " + path);
        Files.Remove(path);
    }
}
