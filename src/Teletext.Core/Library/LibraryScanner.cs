using Teletext.Core.Media;
using Teletext.Core.Subtitles;

namespace Teletext.Core.Library;

/// <param name="SkipUhdHdrFilms">Leave 2160p HDR films out of the gaps.</param>
/// <param name="WantedLanguage">The language a video needs subtitles in, as a <see cref="Language"/> code.</param>
public sealed record ScanOptions(bool SkipUhdHdrFilms = true, string WantedLanguage = Language.English);

/// <param name="Done">Titles read so far.</param>
/// <param name="Current">The title being read now.</param>
public sealed record ScanProgress(int Done, int Total, string Current);

/// <summary>
/// Reads a library's subtitle coverage. It lists show and film folders under each root, finds
/// each video's sidecar subtitles, and probes the video's own streams only when the sidecars do
/// not already cover it. Probes are cached by size and write time. It never writes to the library.
/// </summary>
public sealed class LibraryScanner
{
    /// <summary>Files with these extensions are videos.</summary>
    public static readonly IReadOnlySet<string> VideoExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".mkv", ".mp4", ".m4v", ".avi", ".mov", ".wmv", ".ts", ".m2ts", ".webm", ".mpg", ".mpeg",
    };

    // Plex extras folders hold trailers and featurettes, not episodes.
    private static readonly HashSet<string> ExtrasFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Behind The Scenes", "Deleted Scenes", "Featurettes", "Interviews", "Scenes", "Shorts", "Trailers", "Other", "Extras",
        "System Volume Information",
    };

    private const int MaxDepth = 3;

    private readonly ILibraryDisk _disk;
    private readonly IMediaProbe _probe;
    private readonly ProbeCache _cache;
    private readonly ScanOptions _options;
    private readonly int _parallelism;

    /// <param name="parallelism">Probes run at once. ffprobe on a share is mostly waiting on the network.</param>
    public LibraryScanner(ILibraryDisk disk, IMediaProbe probe, ProbeCache cache, ScanOptions? options = null, int parallelism = 4)
    {
        _disk = disk;
        _probe = probe;
        _cache = cache;
        _options = options ?? new ScanOptions();
        _parallelism = Math.Max(1, parallelism);
    }

    /// <summary>
    /// True for folders a scan skips: hidden and system folders (<c>.x</c>, <c>@eaDir</c>,
    /// <c>#recycle</c>, <c>$RECYCLE.BIN</c>) and Plex extras folders.
    /// </summary>
    public static bool IsSkippedFolder(string name) =>
        name.Length == 0 || name[0] is '.' or '@' or '#' or '$' || ExtrasFolders.Contains(name);

    /// <summary>
    /// True when a folder is one show rather than a TV root: it holds a season folder or a video
    /// named with an episode code such as <c>S01E03</c>.
    /// </summary>
    public static bool IsShowFolder(ILibraryDisk disk, string folder) =>
        disk.EnumerateDirectories(folder).Any(d => ShowFolder.IsSeasonFolder(Path.GetFileName(d)))
        || disk.EnumerateFiles(folder).Any(f => VideoExtensions.Contains(Path.GetExtension(f)) && EpisodeName.Parse(f).Episode is not null);

    /// <summary>
    /// The titles under a root, by name. A TV root lists its show folders, or itself when it is one
    /// show. A film root lists each folder and each video loose at the root.
    /// </summary>
    public IReadOnlyList<string> ListTitles(LibraryRoot root)
    {
        if (root.Kind == LibraryKind.Tv)
        {
            if (IsShowFolder(_disk, root.Path))
            {
                return [root.Path.TrimEnd('\\', '/')];
            }

            return _disk.EnumerateDirectories(root.Path)
                .Where(d => !IsSkippedFolder(Path.GetFileName(d)))
                .OrderBy(d => Path.GetFileName(d), StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        return _disk.EnumerateDirectories(root.Path)
            .Where(d => !IsSkippedFolder(Path.GetFileName(d)))
            .Concat(_disk.EnumerateFiles(root.Path).Where(f => VideoExtensions.Contains(Path.GetExtension(f)) && !FilmName.IsExtra(f)))
            .OrderBy(NameOf, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Reads every title under every root, one title at a time.</summary>
    public async Task<LibraryReport> ScanAsync(IReadOnlyList<LibraryRoot> roots, IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        var work = roots.SelectMany(root => ListTitles(root).Select(location => (root, location))).ToList();
        var titles = new List<TitleCoverage>();
        for (var i = 0; i < work.Count; i++)
        {
            var (root, location) = work[i];
            progress?.Report(new ScanProgress(i, work.Count, NameOf(location)));
            var title = await ScanTitleAsync(root, location, cancellationToken).ConfigureAwait(false);
            if (title.Videos.Count > 0)
            {
                titles.Add(title);
            }
        }

        progress?.Report(new ScanProgress(work.Count, work.Count, ""));

        // Two roots can hold a show of the same name; the deck keys titles by name, so keep the first.
        return new LibraryReport(titles.GroupBy(t => t.Key, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList());
    }

    /// <summary>Reads one show folder, or one film folder or loose film file.</summary>
    public async Task<TitleCoverage> ScanTitleAsync(LibraryRoot root, string location, CancellationToken cancellationToken)
    {
        var loose = root.Kind == LibraryKind.Film && !_disk.DirectoryExists(location) && VideoExtensions.Contains(Path.GetExtension(location));
        var folders = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        var videos = new List<string>();
        if (loose)
        {
            var folder = Path.GetDirectoryName(location) ?? "";
            folders[folder] = _disk.EnumerateFiles(folder).ToList();
            videos.Add(location);
        }
        else
        {
            Collect(location, 0, folders, videos);
            if (root.Kind == LibraryKind.Film)
            {
                videos.RemoveAll(FilmName.IsExtra);
            }
        }

        var read = new VideoCoverage?[videos.Count];
        var options = new ParallelOptions { MaxDegreeOfParallelism = _parallelism, CancellationToken = cancellationToken };
        await Parallel.ForEachAsync(Enumerable.Range(0, videos.Count), options, async (i, token) =>
        {
            var path = videos[i];
            var siblings = folders.TryGetValue(Path.GetDirectoryName(path) ?? "", out var files) ? files : [];
            read[i] = await ReadAsync(root.Kind, path, siblings, token).ConfigureAwait(false);
        }).ConfigureAwait(false);

        var list = read.OfType<VideoCoverage>()
            .OrderBy(v => v.Season)
            .ThenBy(v => v.Episode ?? int.MaxValue)
            .ThenBy(v => v.Path, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var name = loose ? Path.GetFileNameWithoutExtension(location) : NameOf(location);
        return new TitleCoverage(TitleCoverage.KeyFor(root.Kind, name), name, location, root.Kind, root.IsAnime || LooksLikeAnime(list), list);
    }

    /// <summary>True when most videos whose audio language is known play Japanese audio.</summary>
    public static bool LooksLikeAnime(IReadOnlyList<VideoCoverage> videos)
    {
        var known = videos.Where(v => v.AudioLanguage != Language.Undetermined).ToList();
        return known.Count > 0 && known.Count(v => v.AudioLanguage == Language.Japanese) * 2 > known.Count;
    }

    private static string NameOf(string location) => Path.GetFileName(location.TrimEnd('\\', '/'));

    private void Collect(string folder, int depth, Dictionary<string, IReadOnlyList<string>> folders, List<string> videos)
    {
        var files = _disk.EnumerateFiles(folder).ToList();
        folders[folder.TrimEnd('\\', '/')] = files;
        videos.AddRange(files.Where(f => VideoExtensions.Contains(Path.GetExtension(f))));
        if (depth >= MaxDepth)
        {
            return;
        }

        foreach (var sub in _disk.EnumerateDirectories(folder))
        {
            if (!IsSkippedFolder(Path.GetFileName(sub)))
            {
                Collect(sub, depth + 1, folders, videos);
            }
        }
    }

    private async Task<VideoCoverage?> ReadAsync(LibraryKind kind, string path, IReadOnlyList<string> siblings, CancellationToken cancellationToken)
    {
        if (_disk.Stamp(path) is not { } stamp)
        {
            return null;
        }

        var sidecars = Sidecars.For(path, siblings);
        var cached = _cache.Get(path, stamp);
        var error = "";

        // A sidecar that already covers the video saves a probe, which on a share is the slow part.
        if (cached is null && Coverage.Evaluate(sidecars, _options.WantedLanguage) != Verdict.Covered)
        {
            try
            {
                cached = await ProbeAsync(path, stamp, cancellationToken).ConfigureAwait(false);
                _cache.Put(path, cached);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                // Not cached: a share that dropped for a moment should get another try next scan.
                error = ex.Message;
            }
        }

        var tracks = sidecars.Concat(cached?.Embedded ?? []).ToList();
        var verdict = Coverage.Evaluate(tracks, _options.WantedLanguage);
        var skip = kind == LibraryKind.Film && _options.SkipUhdHdrFilms && cached is { IsHdr: true }
            && FilmName.Resolution(cached.Width, cached.Height) == "2160p"
            ? SkipReason.UhdHdr
            : SkipReason.None;

        int season;
        int? episode;
        string code, title;
        if (kind == LibraryKind.Film)
        {
            var film = FilmName.Parse(path);
            season = 0;
            episode = film.Part;
            var resolution = FilmName.Resolution(cached?.Width, cached?.Height);
            code = resolution.Length > 0 ? resolution : Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
            title = film.Display;
        }
        else
        {
            var name = EpisodeName.Parse(path);
            season = name.Season ?? 0;
            episode = name.Episode;
            code = name.Code.Length > 0 ? name.Code : Path.GetFileNameWithoutExtension(path);
            title = name.Title;
        }

        return new VideoCoverage(path, season, episode, code, title, verdict, tracks, cached?.AudioLanguage ?? Language.Undetermined, skip, error);
    }

    private async Task<CachedProbe> ProbeAsync(string path, FileStamp stamp, CancellationToken cancellationToken)
    {
        var info = await _probe.ProbeAsync(path, cancellationToken).ConfigureAwait(false);
        var video = info.VideoStreams.FirstOrDefault();
        return new CachedProbe(
            stamp.Size,
            stamp.LastWriteUtc,
            info.DurationSeconds,
            video?.Width,
            video?.Height,
            video?.IsHdr ?? false,
            Language.Normalize(info.MainAudio?.Language),
            info.SubtitleStreams.Select(SubtitleTrack.FromStream).ToList());
    }
}
