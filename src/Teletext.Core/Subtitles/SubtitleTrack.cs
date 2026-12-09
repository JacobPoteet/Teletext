using Teletext.Core.Media;

namespace Teletext.Core.Subtitles;

public enum TrackSource
{
    /// <summary>A stream inside the video file.</summary>
    Embedded,

    /// <summary>A file beside the video, such as <c>Film.en.srt</c>.</summary>
    Sidecar,
}

public enum TrackFormat
{
    /// <summary>SRT, ASS, WebVTT, mov_text: Plex shows these without a transcode.</summary>
    Text,

    /// <summary>PGS or VobSub pictures: Plex burns these into the video.</summary>
    Image,
}

public enum TrackRole
{
    /// <summary>Every line of dialogue.</summary>
    Full,

    /// <summary>Full, with sound cues for the deaf and hard of hearing.</summary>
    Sdh,

    /// <summary>Only foreign-language lines, shown when the dialogue is in the viewer's language.</summary>
    Forced,

    /// <summary>Anime's "Signs &amp; Songs": on-screen text and lyrics, no dialogue.</summary>
    SignsSongs,
}

/// <param name="Language">A code from <see cref="Subtitles.Language.Normalize"/>.</param>
/// <param name="Codec">The ffprobe codec name, or the sidecar's extension without the dot.</param>
/// <param name="Label">The stream's title tag, or the sidecar's file name.</param>
public sealed record SubtitleTrack(TrackSource Source, string Language, TrackFormat Format, TrackRole Role, string Codec, string Label)
{
    /// <summary>True for a track that carries the dialogue: <see cref="TrackRole.Full"/> or <see cref="TrackRole.Sdh"/>.</summary>
    public bool HasDialogue => Role is TrackRole.Full or TrackRole.Sdh;

    /// <summary>
    /// True for styled ASS or SSA text. Plex plays it, but some clients struggle, so Teletext wants
    /// an SRT beside it and leaves the ASS in place.
    /// </summary>
    public bool IsStyled => Format == TrackFormat.Text && Codec is "ass" or "ssa";

    // ffprobe codec names for subtitles drawn as pictures.
    private static readonly HashSet<string> ImageCodecs = new(StringComparer.OrdinalIgnoreCase)
    {
        "hdmv_pgs_subtitle", "pgssub", "dvd_subtitle", "dvdsub", "dvb_subtitle", "dvbsub", "xsub", "dvb_teletext",
    };

    /// <summary>Reads one embedded subtitle stream.</summary>
    public static SubtitleTrack FromStream(MediaStream stream)
    {
        var codec = (stream.CodecName ?? "").ToLowerInvariant();
        var format = ImageCodecs.Contains(codec) ? TrackFormat.Image : TrackFormat.Text;
        var role = RoleOf(stream.Title, stream.IsForced, stream.IsHearingImpaired);
        return new SubtitleTrack(TrackSource.Embedded, Subtitles.Language.Normalize(stream.Language), format, role, codec, stream.Title ?? "");
    }

    /// <summary>
    /// The role a track plays, from its flags and its title. A title that names signs or songs
    /// wins over the forced flag, since anime releases mark those tracks either way.
    /// </summary>
    public static TrackRole RoleOf(string? title, bool forced, bool hearingImpaired)
    {
        var t = title ?? "";
        if (Contains(t, "sign") || Contains(t, "song"))
        {
            return TrackRole.SignsSongs;
        }

        if (forced || Contains(t, "forced"))
        {
            return TrackRole.Forced;
        }

        return hearingImpaired || HasWord(t, "sdh") || HasWord(t, "cc") || HasWord(t, "hi") ? TrackRole.Sdh : TrackRole.Full;
    }

    private static bool Contains(string text, string part) => text.Contains(part, StringComparison.OrdinalIgnoreCase);

    // "SDH", "English (CC)" or "HI", but not "Chinese" or "Archive".
    private static bool HasWord(string text, string word)
    {
        var tokens = text.Split([' ', '(', ')', '[', ']', '-', '_', '.', ',', '/'], StringSplitOptions.RemoveEmptyEntries);
        return tokens.Any(t => t.Equals(word, StringComparison.OrdinalIgnoreCase));
    }
}
