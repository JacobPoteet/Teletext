using System.Text.Json;
using System.Text.Json.Serialization;

namespace Teletext.Core.Providers;

/// <summary>A subtitle Jacob accepted that waits for tomorrow's downloads.</summary>
public sealed record QueuedFetch(string VideoPath, string TitleKey, SubtitleCandidate Candidate, DateTime QueuedUtc);

/// <summary>
/// Accepted picks past the day's limit, oldest first, saved in the data folder. The deck works
/// through them whenever it is open and downloads are left.
/// </summary>
public sealed class FetchQueue
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _path;
    private readonly object _gate = new();
    private readonly List<QueuedFetch> _items;

    public FetchQueue(string path)
    {
        _path = path;
        _items = File.Exists(path) ? JsonSerializer.Deserialize<List<QueuedFetch>>(File.ReadAllText(path), Options) ?? [] : [];
    }

    public IReadOnlyList<QueuedFetch> Items
    {
        get
        {
            lock (_gate)
            {
                return _items.ToList();
            }
        }
    }

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _items.Count;
            }
        }
    }

    public bool Contains(string videoPath)
    {
        lock (_gate)
        {
            return _items.Any(i => i.VideoPath.Equals(videoPath, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>Queues a pick, replacing any earlier pick for the same video.</summary>
    public void Add(QueuedFetch item)
    {
        lock (_gate)
        {
            _items.RemoveAll(i => i.VideoPath.Equals(item.VideoPath, StringComparison.OrdinalIgnoreCase));
            _items.Add(item);
            Save();
        }
    }

    public void Remove(string videoPath)
    {
        lock (_gate)
        {
            if (_items.RemoveAll(i => i.VideoPath.Equals(videoPath, StringComparison.OrdinalIgnoreCase)) > 0)
            {
                Save();
            }
        }
    }

    private void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(_items, Options));
        File.Move(temp, _path, overwrite: true);
    }
}
