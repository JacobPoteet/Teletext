using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Teletext.Core.Writing;

public enum LedgerAction
{
    /// <summary>Teletext created the file.</summary>
    Wrote,

    /// <summary>Teletext renamed a stray subtitle from <see cref="LedgerEntry.PreviousPath"/> to the Plex name.</summary>
    Renamed,
}

/// <summary>One change Teletext made to a library.</summary>
/// <param name="Id">Unique within the ledger.</param>
/// <param name="Sha256">The file's hash right after the change, in lowercase hex.</param>
/// <param name="Source">Where the subtitle came from: a provider and its file id, or <c>stray</c>.</param>
/// <param name="UndoneUtc">When Undo reversed it, or null.</param>
public sealed record LedgerEntry(
    string Id,
    DateTime WhenUtc,
    LedgerAction Action,
    string Path,
    string? PreviousPath,
    string VideoPath,
    string Sha256,
    string Source,
    DateTime? UndoneUtc = null)
{
    public bool IsUndone => UndoneUtc is not null;
}

public enum UndoResult
{
    Done,

    /// <summary>The file is gone already. Nothing to do.</summary>
    Missing,

    /// <summary>Someone changed the file since Teletext wrote it, so Teletext leaves it alone.</summary>
    Changed,

    /// <summary>A rename can't go back because something now sits at the old name.</summary>
    Blocked,

    AlreadyUndone,
}

/// <summary>
/// Every file Teletext wrote or renamed, saved as JSON in the data folder after each change.
/// Undo trusts the hash: it removes or renames back a file only while it is byte for byte what
/// Teletext left.
/// </summary>
public sealed class Ledger
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _path;
    private readonly ISubtitleFileSystem _files;
    private readonly Func<DateTime> _now;
    private readonly object _gate = new();
    private readonly List<LedgerEntry> _entries;

    public Ledger(string path, ISubtitleFileSystem files, Func<DateTime>? now = null)
    {
        _path = path;
        _files = files;
        _now = now ?? (() => DateTime.UtcNow);
        _entries = Load(path);
    }

    /// <summary>Newest first.</summary>
    public IReadOnlyList<LedgerEntry> Entries
    {
        get
        {
            lock (_gate)
            {
                return _entries.AsEnumerable().Reverse().ToList();
            }
        }
    }

    public static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    public LedgerEntry Record(LedgerAction action, string path, string? previousPath, string videoPath, byte[] bytes, string source)
    {
        var entry = new LedgerEntry(Guid.NewGuid().ToString("N"), _now(), action, path, previousPath, videoPath, Hash(bytes), source);
        lock (_gate)
        {
            _entries.Add(entry);
            Save();
        }

        return entry;
    }

    public UndoResult Undo(string id)
    {
        lock (_gate)
        {
            var index = _entries.FindIndex(e => e.Id == id);
            if (index < 0)
            {
                throw new ArgumentException($"No ledger entry {id}", nameof(id));
            }

            var entry = _entries[index];
            if (entry.IsUndone)
            {
                return UndoResult.AlreadyUndone;
            }

            if (!_files.Exists(entry.Path))
            {
                return UndoResult.Missing;
            }

            if (Hash(_files.ReadAllBytes(entry.Path)) != entry.Sha256)
            {
                return UndoResult.Changed;
            }

            if (entry.Action == LedgerAction.Renamed)
            {
                if (entry.PreviousPath is null || _files.Exists(entry.PreviousPath))
                {
                    return UndoResult.Blocked;
                }

                _files.Move(entry.Path, entry.PreviousPath);
            }
            else
            {
                _files.Delete(entry.Path);
            }

            _entries[index] = entry with { UndoneUtc = _now() };
            Save();
            return UndoResult.Done;
        }
    }

    private static List<LedgerEntry> Load(string path)
    {
        if (!File.Exists(path))
        {
            return [];
        }

        // A ledger that will not read is a fault to surface, never one to paper over: losing it
        // would make Undo forget files Teletext wrote.
        return JsonSerializer.Deserialize<List<LedgerEntry>>(File.ReadAllText(path), Options) ?? [];
    }

    private void Save()
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_path)!);
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(_entries, Options));
        File.Move(temp, _path, overwrite: true);
    }
}
