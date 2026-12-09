using System.Globalization;
using Teletext.App.Mvvm;
using Teletext.Core.Library;
using Teletext.Core.Subtitles;
using Teletext.Theme.Controls;

namespace Teletext.App.ViewModels;

/// <summary>Which titles monitor A lists.</summary>
public enum TitleFilter
{
    All,
    Tv,
    Film,
    Anime,
}

/// <summary>One title on monitor A: a show or film with at least one gap.</summary>
public sealed class TitleRowViewModel(TitleCoverage title)
{
    public TitleCoverage Title { get; } = title;

    public string Key => Title.Key;

    public string Name => Title.Name;

    /// <summary>A one-letter mark: A for anime, F for film, T for TV.</summary>
    public string Mark => Title.IsAnime ? "A" : Title.Kind == LibraryKind.Film ? "F" : "T";

    public string GapText => Title.GapCount.ToString(CultureInfo.InvariantCulture);

    public bool IsUrgent => Title.Urgency == 0;

    public string Detail => $"{Title.Name}: {Plural(Title.GapCount, "video")} need subtitles, of {Title.Videos.Count}";

    public string AutomationName => $"{Detail}. {KindWords.For(Title)}";

    public static string Plural(int count, string noun) =>
        string.Create(CultureInfo.InvariantCulture, $"{count} {noun}{(count == 1 ? "" : "s")}");
}

internal static class KindWords
{
    public static string For(TitleCoverage title)
    {
        var kind = title.Kind == LibraryKind.Film ? "FILM" : "TV";
        return title.IsAnime ? kind + " · ANIME" : kind;
    }
}

/// <summary>One block on the season map: lit when the video needs subtitles.</summary>
public sealed record CellViewModel(string Code, bool IsGap, bool IsSkipped, string Detail);

/// <summary>A row of the season map: <c>S01</c> and one block per episode.</summary>
public sealed record SeasonStripViewModel(string Label, IReadOnlyList<CellViewModel> Cells, string Count);

/// <summary>One video that needs subtitles, as the page lists it.</summary>
public sealed class GapRowViewModel(VideoCoverage video)
{
    public VideoCoverage Video { get; } = video;

    public string Code => Video.Code;

    /// <summary>The episode or film title from the file name. Empty for a file named only by its code.</summary>
    public string Title => Video.Title;

    public string VerdictWord => Coverage.Word(Video.Verdict);

    public bool IsUrgent => Video.Urgency == 0;

    /// <summary>What Teletext found: the audio, then each subtitle track, or why the probe failed.</summary>
    public string Detail
    {
        get
        {
            if (Video.ProbeError.Length > 0)
            {
                return "COULD NOT READ: " + Video.ProbeError.ToUpperInvariant();
            }

            var parts = new List<string>();
            if (Video.AudioLanguage != Language.Undetermined)
            {
                parts.Add(Video.AudioLanguage.ToUpperInvariant() + " AUDIO");
            }

            parts.AddRange(Video.Tracks.Select(Describe));
            if (Video.Tracks.Count == 0)
            {
                parts.Add("NO SUBTITLE TRACKS");
            }

            return string.Join(" · ", parts);
        }
    }

    public string AutomationName => $"{Code} {Title}: {VerdictWord}. {Detail}";

    private static string Describe(SubtitleTrack track)
    {
        var role = track.Role switch
        {
            TrackRole.SignsSongs => " SIGNS",
            TrackRole.Forced => " FORCED",
            TrackRole.Sdh => " SDH",
            _ => "",
        };
        var where = track.Source == TrackSource.Sidecar ? " FILE" : "";
        return $"{track.Language.ToUpperInvariant()} {Codec(track.Codec)}{role}{where}";
    }

    private static string Codec(string codec) => codec switch
    {
        "subrip" => "SRT",
        "hdmv_pgs_subtitle" => "PGS",
        "dvd_subtitle" => "VOBSUB",
        "mov_text" => "TX3G",
        "webvtt" => "VTT",
        _ => codec.ToUpperInvariant(),
    };
}

/// <summary>Monitor B's page for one title: the season map and the videos that need subtitles.</summary>
public sealed class TitlePageViewModel : ObservableObject
{
    public TitlePageViewModel(TitleCoverage title)
    {
        Title = title;
        Strips = BuildStrips(title);
        Gaps = title.Gaps.OrderBy(v => v.Season).ThenBy(v => v.Episode ?? int.MaxValue).Select(v => new GapRowViewModel(v)).ToList();
    }

    public TitleCoverage Title { get; }

    public string Name => Title.Name.ToUpperInvariant();

    public string KindText => KindWords.For(Title);

    public IReadOnlyList<SeasonStripViewModel> Strips { get; }

    public IReadOnlyList<GapRowViewModel> Gaps { get; }

    public string Summary
    {
        get
        {
            var counted = Title.Videos.Count - Title.SkippedCount;
            var line = $"{Title.GapCount} OF {counted} NEED SUBTITLES";
            return Title.SkippedCount > 0 ? line + $" · {Title.SkippedCount} 4K HDR SKIPPED" : line;
        }
    }

    private static List<SeasonStripViewModel> BuildStrips(TitleCoverage title)
    {
        if (title.Kind == LibraryKind.Film)
        {
            return [Strip("VER", title.Videos)];
        }

        return title.Videos
            .GroupBy(v => v.Season)
            .OrderBy(g => g.Key == 0 ? int.MaxValue : g.Key)
            .Select(g => Strip(g.Key == 0 ? "SP" : string.Create(CultureInfo.InvariantCulture, $"S{g.Key:00}"), g.ToList()))
            .ToList();
    }

    private static SeasonStripViewModel Strip(string label, IReadOnlyList<VideoCoverage> videos)
    {
        var cells = videos.Select(v => new CellViewModel(
            v.Code,
            v.IsGap,
            v.Skip != SkipReason.None,
            v.Skip != SkipReason.None ? $"{v.Code}: 4K HDR, skipped" : $"{v.Code}: {Coverage.Word(v.Verdict).ToLowerInvariant()}")).ToList();
        var gaps = cells.Count(c => c.IsGap);
        return new SeasonStripViewModel(label, cells, string.Create(CultureInfo.InvariantCulture, $"{gaps}/{cells.Count}"));
    }
}

/// <summary>One kind of gap on the right-hand plate: a lamp, a word and a count.</summary>
public sealed record GapKindViewModel(string Word, string Digits, LampState Lamp, string Detail);

/// <summary>One library root in the service panel.</summary>
public sealed class LibraryRowViewModel : ObservableObject
{
    private readonly Action<LibraryRowViewModel> _remove;
    private readonly Action _changed;
    private bool _isAnime;

    public LibraryRowViewModel(LibraryRoot root, Action<LibraryRowViewModel> remove, Action changed)
    {
        Path = root.Path;
        Kind = root.Kind;
        _isAnime = root.IsAnime;
        _remove = remove;
        _changed = changed;
        RemoveCommand = new RelayCommand(() => _remove(this));
    }

    public string Path { get; }

    public LibraryKind Kind { get; }

    public string KindWord => Kind == LibraryKind.Film ? "FILM" : "TV";

    public bool IsAnime
    {
        get => _isAnime;
        set
        {
            if (Set(ref _isAnime, value))
            {
                _changed();
            }
        }
    }

    public RelayCommand RemoveCommand { get; }

    public LibraryRoot ToRoot() => new(Path, Kind, IsAnime);
}
