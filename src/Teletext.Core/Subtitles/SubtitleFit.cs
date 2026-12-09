namespace Teletext.Core.Subtitles;

public enum FitVerdict
{
    Fits,

    /// <summary>No timed cues: not an SRT, or an empty one.</summary>
    Empty,

    NotEnglish,

    /// <summary>The last cue ends past the video, so the file belongs to a longer cut.</summary>
    TooLong,
}

/// <summary>Whether a subtitle file can serve a video, checked before Teletext puts it beside one.</summary>
public static class SubtitleFit
{
    /// <summary>Room past the end for credits that run a little longer in another release.</summary>
    public static readonly TimeSpan Slack = TimeSpan.FromSeconds(90);

    /// <param name="durationSeconds">The video's running time, or null to skip the length check.</param>
    public static FitVerdict Check(IReadOnlyList<SrtCue> cues, double? durationSeconds)
    {
        if (cues.Count == 0)
        {
            return FitVerdict.Empty;
        }

        if (!SrtFile.LooksEnglish(cues))
        {
            return FitVerdict.NotEnglish;
        }

        if (durationSeconds is { } seconds && seconds > 0 && SrtFile.LastCueEnd(cues) > TimeSpan.FromSeconds(seconds) + Slack)
        {
            return FitVerdict.TooLong;
        }

        return FitVerdict.Fits;
    }

    public static FitVerdict Check(byte[] bytes, double? durationSeconds) => Check(SrtFile.Parse(SrtFile.Decode(bytes)), durationSeconds);

    public static string Word(FitVerdict verdict) => verdict switch
    {
        FitVerdict.Fits => "FITS",
        FitVerdict.Empty => "NO CUES",
        FitVerdict.NotEnglish => "NOT ENGLISH",
        _ => "RUNS PAST THE END",
    };
}
