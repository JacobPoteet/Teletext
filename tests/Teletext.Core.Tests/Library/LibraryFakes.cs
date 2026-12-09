using Teletext.Core.Library;
using Teletext.Core.Media;

namespace Teletext.Core.Tests.Library;

/// <summary>A folder tree in memory. Paths use drive letters such as <c>X:\TV</c>.</summary>
internal sealed class FakeLibraryDisk : ILibraryDisk
{
    private readonly Dictionary<string, FileStamp> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _folders = new(StringComparer.OrdinalIgnoreCase);

    public void AddFile(string path, long size, DateTime? lastWrite = null)
    {
        _files[path] = new FileStamp(size, lastWrite ?? new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        for (var dir = Path.GetDirectoryName(path); !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir))
        {
            _folders.Add(dir);
        }
    }

    public bool DirectoryExists(string path) => _folders.Contains(path.TrimEnd('\\'));

    public IEnumerable<string> EnumerateDirectories(string path) =>
        _folders.Where(f => string.Equals(Path.GetDirectoryName(f), path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)).ToList();

    public IEnumerable<string> EnumerateFiles(string path) =>
        _files.Keys.Where(f => string.Equals(Path.GetDirectoryName(f), path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)).ToList();

    public FileStamp? Stamp(string path) => _files.TryGetValue(path, out var stamp) ? stamp : null;
}

/// <summary>Answers probes from a table and counts the calls.</summary>
internal sealed class CountingProbe : IMediaProbe
{
    public Dictionary<string, MediaInfo> Results { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<string> Calls { get; } = [];

    public Task<MediaInfo> ProbeAsync(string path, CancellationToken cancellationToken)
    {
        lock (Calls)
        {
            Calls.Add(path);
        }

        return Results.TryGetValue(path, out var info)
            ? Task.FromResult(info)
            : throw new IOException("ffprobe could not open the file");
    }
}

/// <summary>Builds probe results for tests.</summary>
internal static class Probes
{
    public static MediaStream Sub(string codec, string? language, string? title = null, bool forced = false) =>
        new() { Type = StreamType.Subtitle, CodecName = codec, Language = language, Title = title, IsForced = forced };

    public static MediaInfo Plain(
        MediaStream? subtitle = null,
        string audio = "eng",
        int width = 1920,
        int height = 1080,
        string transfer = "bt709")
    {
        var streams = new List<MediaStream>
        {
            new() { Index = 0, Type = StreamType.Video, CodecName = "h264", Width = width, Height = height, ColorTransfer = transfer, FrameRate = 23.976 },
            new() { Index = 1, Type = StreamType.Audio, CodecName = "aac", Language = audio, IsDefault = true },
        };
        if (subtitle is not null)
        {
            streams.Add(subtitle with { Index = 2 });
        }

        return new MediaInfo { DurationSeconds = 1320, Streams = streams };
    }
}
