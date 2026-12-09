using System.Globalization;
using System.Text.RegularExpressions;
using Teletext.Core.Library;
using Teletext.Core.Subtitles;

namespace Teletext.Core.Identity;

/// <summary>Everything Teletext knows about a video when it searches for subtitles.</summary>
/// <param name="Title">The show's or film's title, without the year.</param>
/// <param name="SceneName">The original release name from Sonarr or Radarr, or null.</param>
/// <param name="Tracks">The subtitle tracks the scan found, sidecars first, then embedded in stream order.</param>
public sealed record VideoIdentity(
    string Path,
    LibraryKind Kind,
    string Title,
    int? Year,
    int? Season,
    int? Episode,
    ReleaseName Release,
    string? SceneName,
    MediaIds Ids,
    double? DurationSeconds,
    double? FrameRate,
    string? PlexRatingKey,
    IReadOnlyList<SubtitleTrack>? Tracks = null)
{
    /// <summary>The embedded subtitle tracks, in the order ffmpeg numbers them for <c>-map 0:s:N</c>.</summary>
    public IReadOnlyList<SubtitleTrack> EmbeddedTracks => (Tracks ?? []).Where(t => t.Source == TrackSource.Embedded).ToList();

    public bool IsEpisode => Kind == LibraryKind.Tv;

    /// <summary>Short text for the deck: <c>WEB · AMZN · NTb · 1080p</c>.</summary>
    public string ReleaseText => string.Join(" · ", new[]
    {
        Release.Source == RipSource.Unknown ? "" : Release.Source.ToString().ToUpperInvariant() + (Release.IsRemux ? " REMUX" : ""),
        Release.Service,
        Release.Group,
        Release.Resolution,
    }.Where(s => s.Length > 0));
}

public sealed record CatalogStatus(string Name, bool Ok, int Files, string Error);

/// <summary>What Plex, Sonarr and Radarr know, looked up by file name.</summary>
public sealed partial class IdentityIndex
{
    private readonly Dictionary<string, KnownFile> _files;

    private IdentityIndex(Dictionary<string, KnownFile> files, IReadOnlyList<CatalogStatus> statuses)
    {
        _files = files;
        Statuses = statuses;
    }

    public static IdentityIndex Empty { get; } = new(new(StringComparer.OrdinalIgnoreCase), []);

    /// <summary>One line per catalog: whether it answered and how many files it knew.</summary>
    public IReadOnlyList<CatalogStatus> Statuses { get; }

    /// <summary>Loads every catalog. One that fails is reported in <see cref="Statuses"/> and the rest still count.</summary>
    public static async Task<IdentityIndex> LoadAsync(IEnumerable<ILibraryCatalog> catalogs, CancellationToken cancellationToken)
    {
        var files = new Dictionary<string, KnownFile>(StringComparer.OrdinalIgnoreCase);
        var statuses = new List<CatalogStatus>();
        foreach (var catalog in catalogs)
        {
            try
            {
                var known = await catalog.LoadAsync(cancellationToken).ConfigureAwait(false);
                foreach (var file in known)
                {
                    files[file.FileName] = files.TryGetValue(file.FileName, out var had) ? Merge(had, file) : file;
                }

                statuses.Add(new CatalogStatus(catalog.Name, true, known.Count, ""));
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException)
            {
                cancellationToken.ThrowIfCancellationRequested();
                statuses.Add(new CatalogStatus(catalog.Name, false, 0, ex.Message));
            }
        }

        return new IdentityIndex(files, statuses);
    }

    public KnownFile? Find(string videoPath) => _files.TryGetValue(System.IO.Path.GetFileName(videoPath), out var f) ? f : null;

    public VideoIdentity Resolve(TitleCoverage title, VideoCoverage video)
    {
        var known = Find(video.Path);
        string name;
        int? year;
        if (title.Kind == LibraryKind.Film)
        {
            var film = FilmName.Parse(video.Path);
            (name, year) = (film.Title, film.Year);
        }
        else
        {
            (name, year) = SplitYear(title.Name);
        }

        var fromFile = ReleaseName.Parse(System.IO.Path.GetFileName(video.Path));
        var fromScene = ReleaseName.Parse(known?.SceneName);
        var release = new ReleaseName(
            fromScene.Source != RipSource.Unknown ? fromScene.Source : fromFile.Source,
            fromScene.Resolution.Length > 0 ? fromScene.Resolution : fromFile.Resolution,
            fromScene.Service.Length > 0 ? fromScene.Service : fromFile.Service,
            fromScene.Group.Length > 0 ? fromScene.Group : known?.ReleaseGroup ?? fromFile.Group,
            fromScene.IsRemux || fromFile.IsRemux);

        return new VideoIdentity(
            video.Path,
            title.Kind,
            name,
            year,
            title.Kind == LibraryKind.Tv ? video.Season : null,
            title.Kind == LibraryKind.Tv ? video.Episode : null,
            release,
            known?.SceneName,
            known?.Ids ?? MediaIds.None,
            video.DurationSeconds,
            video.FrameRate,
            known?.PlexRatingKey,
            video.Tracks);
    }

    private static KnownFile Merge(KnownFile a, KnownFile b) => new(
        a.FileName,
        a.SceneName ?? b.SceneName,
        a.ReleaseGroup ?? b.ReleaseGroup,
        a.Ids.Or(b.Ids),
        a.PlexRatingKey ?? b.PlexRatingKey);

    private static (string Name, int? Year) SplitYear(string folder) =>
        TrailingYear().Match(folder) is { Success: true } m
            ? (m.Groups[1].Value.Trim(), int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture))
            : (folder, null);

    [GeneratedRegex(@"^(.*?)\s*\((\d{4})\)\s*$")]
    private static partial Regex TrailingYear();
}
