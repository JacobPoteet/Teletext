using System.Globalization;
using Teletext.Core.Identity;
using Teletext.Core.Providers;

namespace Teletext.Core.Fetching;

/// <summary>A candidate with its score out of 100 and the reasons, short enough for the deck.</summary>
public sealed record ScoredCandidate(SubtitleCandidate Candidate, int Score, IReadOnlyList<string> Reasons)
{
    public bool IsHashMatch => Candidate.HashMatch;
}

/// <summary>
/// Ranks candidates against the video. A hash match wins outright. Otherwise the release group,
/// rip source and frame rate decide, because subtitles timed for one cut drift on another.
/// Jacob wants plain subtitles, so SDH ranks below them.
/// </summary>
public static class Scoring
{
    /// <summary>The score a season batch takes without asking, from v0.3.</summary>
    public const int AutoAccept = 80;

    /// <summary>The score of the video's own ASS track, converted.</summary>
    public const int EmbeddedScore = 95;

    public static IReadOnlyList<ScoredCandidate> Rank(VideoIdentity video, IEnumerable<SubtitleCandidate> candidates) =>
        candidates
            .Select(c => Score(video, c))
            .OfType<ScoredCandidate>()
            .OrderByDescending(s => s.Score)
            .ThenByDescending(s => s.Candidate.Downloads)
            .ToList();

    /// <summary>The candidate's score, or null when it is for another episode.</summary>
    public static ScoredCandidate? Score(VideoIdentity video, SubtitleCandidate candidate)
    {
        if (video.IsEpisode
            && ((candidate.Season is { } s && video.Season is { } vs && s != vs)
                || (candidate.Episode is { } e && video.Episode is { } ve && e != ve)))
        {
            return null;
        }

        // The video's own ASS track: timed for this exact file, so it beats any download, but it
        // loses styling and its signs, so a true hash match still wins.
        if (candidate.Provider == EmbeddedAssSource.ProviderName)
        {
            return new ScoredCandidate(candidate, EmbeddedScore, ["FROM THIS FILE", "NO STYLING", "NO DOWNLOAD"]);
        }

        var reasons = new List<string>();
        if (candidate.HashMatch)
        {
            reasons.Add("HASH MATCH");
            if (candidate.HearingImpaired)
            {
                reasons.Add("SDH");
            }

            return new ScoredCandidate(candidate, candidate.HearingImpaired ? 98 : 100, reasons);
        }

        var score = 40.0;
        var release = candidate.Release;
        var mine = video.Release;

        if (mine.Group.Length > 0 && release.Group.Equals(mine.Group, StringComparison.OrdinalIgnoreCase))
        {
            score += 25;
            reasons.Add("GROUP " + release.Group);
        }

        if (mine.SameSource(release))
        {
            score += 15;
            reasons.Add(release.Source.ToString().ToUpperInvariant());
        }
        else if (mine.Source != RipSource.Unknown && release.Source != RipSource.Unknown)
        {
            score -= 15;
            reasons.Add(release.Source.ToString().ToUpperInvariant() + " NOT " + mine.Source.ToString().ToUpperInvariant());
        }

        if (mine.Service.Length > 0 && release.Service == mine.Service)
        {
            score += 5;
            reasons.Add(release.Service);
        }

        if (mine.Resolution.Length > 0 && release.Resolution == mine.Resolution)
        {
            score += 3;
        }

        if (candidate.FrameRate is { } fps && video.FrameRate is { } vfps)
        {
            if (Math.Abs(fps - vfps) < 0.05)
            {
                score += 10;
                reasons.Add(fps.ToString("0.###", CultureInfo.InvariantCulture) + " FPS");
            }
            else
            {
                score -= 25;
                reasons.Add(fps.ToString("0.###", CultureInfo.InvariantCulture) + " FPS NOT " + vfps.ToString("0.###", CultureInfo.InvariantCulture));
            }
        }

        if (video.IsEpisode && candidate.Episode is null)
        {
            score -= 3;
            reasons.Add("SEASON PACK");
        }

        if (candidate.HearingImpaired)
        {
            score -= 5;
            reasons.Add("SDH");
        }

        if (candidate.MachineTranslated)
        {
            score -= 40;
            reasons.Add("MACHINE TRANSLATED");
        }

        if (candidate.Trusted)
        {
            score += 3;
        }

        score += Math.Min(5, Math.Log10(candidate.Downloads + 1) * 1.5);
        return new ScoredCandidate(candidate, (int)Math.Clamp(Math.Round(score), 0, 99), reasons);
    }
}
