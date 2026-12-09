using System.Collections.ObjectModel;
using System.Globalization;
using Teletext.App.Mvvm;
using Teletext.Core.Fetching;
using Teletext.Core.Identity;
using Teletext.Core.Library;
using Teletext.Core.Providers;
using Teletext.Theme.Controls;

namespace Teletext.App.ViewModels;

/// <summary>One candidate on the search page: its score, where it came from, and why it scored so.</summary>
public sealed class CandidateRowViewModel(ScoredCandidate scored)
{
    public ScoredCandidate Scored { get; } = scored;

    public SubtitleCandidate Candidate => Scored.Candidate;

    public string ScoreText => Scored.Score.ToString(CultureInfo.InvariantCulture).PadLeft(3);

    /// <summary>Two letters for the source: OS for OpenSubtitles, DL for SubDL, IN for the video's own track.</summary>
    public string ProviderMark => Candidate.Provider switch
    {
        OpenSubtitlesProvider.ProviderName => "OS",
        EmbeddedAssSource.ProviderName => "IN",
        _ => "DL",
    };

    public string Release => Candidate.ReleaseName.Length > 0 ? Candidate.ReleaseName : "(NO RELEASE NAME)";

    public string Reasons => string.Join(" · ", Scored.Reasons);

    public string AutomationName => $"Score {Scored.Score} from {Candidate.Provider}: {Release}. {Reasons}";
}

/// <summary>
/// Monitor B's search page for one video: what Teletext knows about the rip, any stray SRT that
/// could fill the gap for free, and the ranked candidates.
/// </summary>
public sealed class SearchPageViewModel : ObservableObject
{
    private string _status = "SEARCHING...";
    private bool _isSearching = true;

    public SearchPageViewModel(TitleCoverage title, GapRowViewModel gap, VideoIdentity identity)
    {
        Title = title;
        Gap = gap;
        Identity = identity;
        Strays = gap.Video.StrayFiles.Select(Path.GetFileName).OfType<string>().ToList();
    }

    public TitleCoverage Title { get; }

    public GapRowViewModel Gap { get; }

    public VideoIdentity Identity { get; }

    public string Heading => (Gap.Code + " " + Gap.Title).Trim().ToUpperInvariant();

    public string TitleName => Title.Name.ToUpperInvariant();

    /// <summary>What the rip is, as far as names and catalogs tell: <c>WEB · HULU · NTb · 1080p · 23.976 FPS</c>.</summary>
    public string ReleaseLine
    {
        get
        {
            var parts = new List<string>();
            if (Identity.ReleaseText.Length > 0)
            {
                parts.Add(Identity.ReleaseText.ToUpperInvariant());
            }

            if (Identity.FrameRate is { } fps)
            {
                parts.Add(fps.ToString("0.###", CultureInfo.InvariantCulture) + " FPS");
            }

            if (Identity.DurationSeconds is { } seconds)
            {
                parts.Add(TimeSpan.FromSeconds(seconds).ToString(seconds >= 3600 ? @"h\:mm\:ss" : @"m\:ss", CultureInfo.InvariantCulture));
            }

            return parts.Count == 0 ? "RIP UNKNOWN" : string.Join(" · ", parts);
        }
    }

    /// <summary>Which ids Teletext searches with, or that it falls back to the name.</summary>
    public string IdLine
    {
        get
        {
            var ids = Identity.Ids;
            var imdb = Identity.IsEpisode ? ids.ShowImdbId : ids.ImdbId;
            var tmdb = Identity.IsEpisode ? ids.ShowTmdbId : ids.TmdbId;
            return imdb is not null ? "IMDB " + imdb.ToUpperInvariant()
                : tmdb is { } t ? "TMDB " + t.ToString(CultureInfo.InvariantCulture)
                : "NO ID. SEARCHING BY NAME";
        }
    }

    public IReadOnlyList<string> Strays { get; }

    public bool HasStray => Strays.Count > 0;

    public string StrayLine => HasStray ? "STRAY SRT: " + Strays[0].ToUpperInvariant() : "";

    public ObservableCollection<CandidateRowViewModel> Candidates { get; } = [];

    public bool IsSearching
    {
        get => _isSearching;
        set => Set(ref _isSearching, value);
    }

    /// <summary>One line under the list: what each provider found, or what just happened.</summary>
    public string Status
    {
        get => _status;
        set => Set(ref _status, value);
    }
}

/// <summary>A service's lamp on the deck and in Setup: off when not set up, lit when it answered, blinking when it failed.</summary>
public sealed record ServiceLampViewModel(string Word, LampState Lamp, bool Blink, string Detail);
