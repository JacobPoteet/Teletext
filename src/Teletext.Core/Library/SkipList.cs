using System.Text.Json;

namespace Teletext.Core.Library;

/// <summary>
/// Videos Jacob wants no subtitles for, by path, saved in the data folder. A skipped video leaves
/// the gap list and the batch, and Unskip brings it back.
/// </summary>
public sealed class SkipList
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    private readonly string? _path;
    private readonly HashSet<string> _paths;

    /// <param name="path">The JSON file. Null keeps the list in memory, for tests.</param>
    public SkipList(string? path = null)
    {
        _path = path;
        _paths = new HashSet<string>(Load(path), StringComparer.OrdinalIgnoreCase);
    }

    public int Count => _paths.Count;

    public bool Contains(string videoPath) => _paths.Contains(videoPath);

    public void Add(string videoPath)
    {
        if (_paths.Add(videoPath))
        {
            Save();
        }
    }

    /// <summary>Unskips every video under <paramref name="folder"/>, such as one title's.</summary>
    public int RemoveUnder(string folder)
    {
        var prefix = folder.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        var removed = _paths.RemoveWhere(p => p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        if (removed > 0)
        {
            Save();
        }

        return removed;
    }

    private static IEnumerable<string> Load(string? path)
    {
        try
        {
            return path is not null && File.Exists(path) ? JsonSerializer.Deserialize<List<string>>(File.ReadAllText(path)) ?? [] : [];
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private void Save()
    {
        if (_path is null)
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(_path) ?? ".");
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(_paths.Order(StringComparer.OrdinalIgnoreCase).ToList(), Options));
        File.Move(temp, _path, overwrite: true);
    }
}
