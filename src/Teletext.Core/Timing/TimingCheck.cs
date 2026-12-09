using System.Globalization;
using Teletext.Core.Identity;
using Teletext.Core.Subtitles;

namespace Teletext.Core.Timing;

/// <summary>Lines a subtitle up with the video's speech. alass does it; tests use a fake.</summary>
public interface ITimingAligner
{
    /// <summary>The bytes to write: the aligned SRT when the check took it, else <paramref name="srt"/> unchanged.</summary>
    Task<AlignResult> AlignAsync(VideoIdentity video, byte[] srt, CancellationToken cancellationToken);
}

public enum AlignOutcome
{
    /// <summary>The cues already sat on the speech.</summary>
    InSync,

    /// <summary>Teletext took the shifted timing.</summary>
    Shifted,

    /// <summary>The aligner's answer failed a sanity check, so the original timing stays.</summary>
    Refused,

    /// <summary>The aligner did not run or failed. The original timing stays.</summary>
    Skipped,
}

/// <param name="Offset">The median shift alass applied.</param>
/// <param name="Spread">How far the largest single shift strays from the median: a split cut when large.</param>
public sealed record AlignVerdict(AlignOutcome Outcome, TimeSpan Offset, TimeSpan Spread, string Reason = "")
{
    /// <summary>Short text for the deck: <c>TIMING SHIFTED +1.2 S</c>.</summary>
    public string Word => Outcome switch
    {
        AlignOutcome.InSync => "TIMING IN SYNC",
        AlignOutcome.Shifted => "TIMING SHIFTED " + Seconds(Offset) + (Spread > TimeSpan.FromSeconds(1) ? " (SPLIT)" : ""),
        AlignOutcome.Refused => "TIMING KEPT: " + Reason,
        _ => "TIMING NOT CHECKED" + (Reason.Length > 0 ? ": " + Reason : ""),
    };

    private static string Seconds(TimeSpan t) =>
        (t >= TimeSpan.Zero ? "+" : "-") + Math.Abs(t.TotalSeconds).ToString("0.0", CultureInfo.InvariantCulture) + " S";
}

public sealed record AlignResult(byte[] Bytes, AlignVerdict Verdict);

/// <summary>
/// Judges an aligner's answer. alass moves cues to where it hears speech; it cannot say how sure it
/// is, so Teletext keeps the original timing when the answer looks broken: cues lost, a shift past
/// ten minutes, or cues pushed outside the video.
/// </summary>
public static class TimingCheck
{
    /// <summary>Shifts smaller than this are noise.</summary>
    public static readonly TimeSpan InSyncBelow = TimeSpan.FromMilliseconds(100);

    public static readonly TimeSpan LargestShift = TimeSpan.FromMinutes(10);

    public static AlignVerdict Judge(IReadOnlyList<SrtCue> before, IReadOnlyList<SrtCue> after, double? durationSeconds)
    {
        if (after.Count != before.Count)
        {
            return new AlignVerdict(AlignOutcome.Refused, TimeSpan.Zero, TimeSpan.Zero, "CUES LOST");
        }

        if (before.Count == 0)
        {
            return new AlignVerdict(AlignOutcome.InSync, TimeSpan.Zero, TimeSpan.Zero);
        }

        var shifts = before.Zip(after, (b, a) => a.Start - b.Start).OrderBy(d => d).ToList();
        var median = shifts[shifts.Count / 2];
        var spread = shifts.Max(d => (d - median).Duration());
        if (shifts.All(d => d.Duration() < InSyncBelow))
        {
            return new AlignVerdict(AlignOutcome.InSync, median, spread);
        }

        if (shifts.Any(d => d.Duration() > LargestShift))
        {
            return new AlignVerdict(AlignOutcome.Refused, median, spread, "SHIFT TOO LARGE");
        }

        if (after.Any(c => c.Start < TimeSpan.Zero)
            || (durationSeconds is { } d && SrtFile.LastCueEnd(after) > TimeSpan.FromSeconds(d) + SubtitleFit.Slack))
        {
            return new AlignVerdict(AlignOutcome.Refused, median, spread, "OUTSIDE THE VIDEO");
        }

        return new AlignVerdict(AlignOutcome.Shifted, median, spread);
    }
}
