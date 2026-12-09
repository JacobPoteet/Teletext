using Teletext.Core.Subtitles;

namespace Teletext.Core.Library;

public enum LibraryKind
{
    Tv,
    Film,
}

/// <summary>A library folder from settings: a TV or film root, and whether it holds anime.</summary>
public sealed record LibraryRoot(string Path, LibraryKind Kind, bool IsAnime = false);

/// <summary>One video and what its subtitles cover.</summary>
/// <param name="Code">An episode's <c>S01E03</c>, or a film version's picture size such as <c>1080p</c>.</param>
/// <param name="AudioLanguage">The main audio's language code, or <c>und</c>.</param>
/// <param name="ProbeError">Why ffprobe could not read the file, or empty.</param>
/// <param name="DurationSeconds">The running time from ffprobe, or null when the video was not probed.</param>
/// <param name="Strays">SRT files nearby that Plex ignores, which Teletext can rename to the Plex name. Likeliest first.</param>
public sealed record VideoCoverage(
    string Path,
    int Season,
    int? Episode,
    string Code,
    string Title,
    Verdict Verdict,
    IReadOnlyList<SubtitleTrack> Tracks,
    string AudioLanguage,
    string ProbeError = "",
    IReadOnlyList<string>? Strays = null,
    double? DurationSeconds = null,
    double? FrameRate = null,
    bool Skipped = false)
{
    /// <summary><see cref="Strays"/>, never null.</summary>
    public IReadOnlyList<string> StrayFiles => Strays ?? [];

    /// <summary>True for a gap a stray SRT nearby may fill.</summary>
    public bool HasStray => IsGap && StrayFiles.Count > 0;

    /// <summary>True when the video needs subtitles and the deck should list it. Jacob can skip one he wants none for.</summary>
    public bool IsGap => !Skipped && Verdict != Verdict.Covered;

    /// <summary>True when the main audio is in a known language other than English, as with most anime.</summary>
    public bool HasForeignAudio => AudioLanguage != Language.Undetermined && AudioLanguage != Language.English;

    /// <summary>Lower sorts first: missing dialogue under foreign audio, then missing, signs only, untagged, pictures, ASS.</summary>
    public int Urgency => Verdict switch
    {
        Verdict.Missing when HasForeignAudio => 0,
        Verdict.SignsOnly when HasForeignAudio => 0,
        Verdict.Missing => 1,
        Verdict.SignsOnly => 2,
        Verdict.Unknown => 3,
        Verdict.ImageOnly => 4,
        Verdict.AssOnly => 5,
        _ => 6,
    };
}

/// <summary>A show, or a film with its versions, and the coverage of each video in it.</summary>
/// <param name="Key">The show's folder name, or <c>film:</c> and the film's name, so a show and a film with one name stay apart.</param>
public sealed record TitleCoverage(string Key, string Name, string Location, LibraryKind Kind, bool IsAnime, IReadOnlyList<VideoCoverage> Videos)
{
    public IEnumerable<VideoCoverage> Gaps => Videos.Where(v => v.IsGap);

    public int GapCount => Videos.Count(v => v.IsGap);

    /// <summary>Videos with this verdict, leaving out skipped ones.</summary>
    public int Count(Verdict verdict) => Videos.Count(v => v.Verdict == verdict && !v.Skipped);

    public int SkippedCount => Videos.Count(v => v.Skipped);

    /// <summary>The title with each video's <see cref="VideoCoverage.Skipped"/> set from <paramref name="skips"/>.</summary>
    public TitleCoverage WithSkips(SkipList skips) => this with
    {
        Videos = Videos.Select(v => v with { Skipped = skips.Contains(v.Path) }).ToList(),
    };

    /// <summary>The most urgent gap's <see cref="VideoCoverage.Urgency"/>, or past every gap when there is none.</summary>
    public int Urgency => Gaps.Select(v => v.Urgency).DefaultIfEmpty(int.MaxValue).Min();

    public static string KeyFor(LibraryKind kind, string name) => kind == LibraryKind.Film ? "film:" + name : name;
}

/// <summary>Every title a scan read, with the ones that have gaps sorted most urgent first.</summary>
public sealed record LibraryReport(IReadOnlyList<TitleCoverage> Titles)
{
    public static LibraryReport Empty { get; } = new([]);

    /// <summary>Titles with gaps: most urgent first, then most gaps, then by name.</summary>
    public IReadOnlyList<TitleCoverage> WithGaps => Titles
        .Where(t => t.GapCount > 0)
        .OrderBy(t => t.Urgency)
        .ThenByDescending(t => t.GapCount)
        .ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
        .ToList();

    public int VideoCount => Titles.Sum(t => t.Videos.Count);

    public int GapCount => Titles.Sum(t => t.GapCount);

    public int CoveredCount => Titles.Sum(t => t.Count(Verdict.Covered));

    public int SkippedCount => Titles.Sum(t => t.SkippedCount);

    public int Count(Verdict verdict) => Titles.Sum(t => t.Count(verdict));

    public LibraryReport WithSkips(SkipList skips) => new(Titles.Select(t => t.WithSkips(skips)).ToList());

    /// <summary>The report with one title replaced, or added when it is new.</summary>
    public LibraryReport With(TitleCoverage title)
    {
        var titles = Titles.Where(t => t.Key != title.Key).Append(title).ToList();
        return new LibraryReport(titles);
    }
}
