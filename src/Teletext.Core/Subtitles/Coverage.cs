namespace Teletext.Core.Subtitles;

/// <summary>How well a video's subtitles cover the wanted language. Listed best first.</summary>
public enum Verdict
{
    /// <summary>A plain text track (SRT, mov_text, WebVTT) with the dialogue in the wanted language, sidecar or embedded.</summary>
    Covered,

    /// <summary>The dialogue in the wanted language only as styled ASS or SSA. Teletext adds an SRT and keeps the ASS.</summary>
    AssOnly,

    /// <summary>The dialogue in the wanted language only as pictures (PGS, VobSub). Plex burns these in.</summary>
    ImageOnly,

    /// <summary>A dialogue track with no language tag. It may well be the wanted one.</summary>
    Unknown,

    /// <summary>Only forced or signs-and-songs tracks in the wanted language.</summary>
    SignsOnly,

    /// <summary>Nothing in the wanted language.</summary>
    Missing,
}

public static class Coverage
{
    /// <summary>The verdict for a video's tracks against <paramref name="wanted"/>, a language code.</summary>
    public static Verdict Evaluate(IEnumerable<SubtitleTrack> tracks, string wanted = Language.English)
    {
        var list = tracks.ToList();
        var wantedTracks = list.Where(t => t.Language == wanted).ToList();
        if (wantedTracks.Any(t => t.HasDialogue && t.Format == TrackFormat.Text && !t.IsStyled))
        {
            return Verdict.Covered;
        }

        if (wantedTracks.Any(t => t.HasDialogue && t.IsStyled))
        {
            return Verdict.AssOnly;
        }

        if (wantedTracks.Any(t => t.HasDialogue))
        {
            return Verdict.ImageOnly;
        }

        if (list.Any(t => t.Language == Language.Undetermined && t.HasDialogue))
        {
            return Verdict.Unknown;
        }

        return wantedTracks.Count > 0 ? Verdict.SignsOnly : Verdict.Missing;
    }

    /// <summary>The word the deck prints beside a verdict's lamp.</summary>
    public static string Word(Verdict verdict) => verdict switch
    {
        Verdict.Covered => "COVERED",
        Verdict.AssOnly => "ASS ONLY",
        Verdict.ImageOnly => "IMAGE ONLY",
        Verdict.Unknown => "UNTAGGED",
        Verdict.SignsOnly => "SIGNS ONLY",
        _ => "MISSING",
    };
}
