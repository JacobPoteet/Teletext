using Teletext.Core.Media;
using Teletext.Core.Subtitles;

namespace Teletext.Core.Tests.Subtitles;

public class LanguageTests
{
    [Theory]
    [InlineData("eng", "en")]
    [InlineData("en", "en")]
    [InlineData("English", "en")]
    [InlineData("en-US", "en")]
    [InlineData("jpn", "ja")]
    [InlineData("ger", "de")]
    [InlineData("deu", "de")]
    [InlineData("und", "und")]
    [InlineData("", "und")]
    [InlineData(null, "und")]
    [InlineData("tha", "tha")]
    [InlineData("Signs", "und")]
    public void Normalizes_tags(string? tag, string code) => Assert.Equal(code, Language.Normalize(tag));
}

public class SubtitleTrackTests
{
    [Theory]
    [InlineData("Signs & Songs", false, false, TrackRole.SignsSongs)]
    [InlineData("Signs/Songs [Commie]", true, false, TrackRole.SignsSongs)]
    [InlineData("English", true, false, TrackRole.Forced)]
    [InlineData("Forced", false, false, TrackRole.Forced)]
    [InlineData("English (SDH)", false, false, TrackRole.Sdh)]
    [InlineData("English CC", false, false, TrackRole.Sdh)]
    [InlineData(null, false, true, TrackRole.Sdh)]
    [InlineData("Full Subtitles", false, false, TrackRole.Full)]
    [InlineData("Chinese", false, false, TrackRole.Full)]
    [InlineData(null, false, false, TrackRole.Full)]
    public void Reads_the_role_from_title_and_flags(string? title, bool forced, bool hi, TrackRole role) =>
        Assert.Equal(role, SubtitleTrack.RoleOf(title, forced, hi));

    [Theory]
    [InlineData("subrip", TrackFormat.Text)]
    [InlineData("ass", TrackFormat.Text)]
    [InlineData("mov_text", TrackFormat.Text)]
    [InlineData("hdmv_pgs_subtitle", TrackFormat.Image)]
    [InlineData("dvd_subtitle", TrackFormat.Image)]
    public void Tells_text_from_pictures(string codec, TrackFormat format)
    {
        var track = SubtitleTrack.FromStream(new MediaStream { Type = StreamType.Subtitle, CodecName = codec, Language = "eng" });

        Assert.Equal(format, track.Format);
        Assert.Equal("en", track.Language);
        Assert.Equal(TrackSource.Embedded, track.Source);
    }
}

public class SidecarsTests
{
    private const string Video = @"X:\Films\Example Film (1999)\Example Film (1999).mkv";

    private static IReadOnlyList<SubtitleTrack> Find(params string[] names) =>
        Sidecars.For(Video, names.Select(n => @"X:\Films\Example Film (1999)\" + n).Append(Video));

    [Fact]
    public void Reads_language_and_flags_the_plex_way()
    {
        var tracks = Find("Example Film (1999).en.srt", "Example Film (1999).en.forced.srt", "Example Film (1999).eng.sdh.srt", "Example Film (1999).es.srt");

        Assert.Collection(
            tracks,
            t => Assert.Equal(("en", TrackRole.Full), (t.Language, t.Role)),
            t => Assert.Equal(("en", TrackRole.Forced), (t.Language, t.Role)),
            t => Assert.Equal(("en", TrackRole.Sdh), (t.Language, t.Role)),
            t => Assert.Equal(("es", TrackRole.Full), (t.Language, t.Role)));
    }

    [Fact]
    public void A_sidecar_with_no_language_is_untagged()
    {
        var track = Assert.Single(Find("Example Film (1999).srt"));

        Assert.Equal(Language.Undetermined, track.Language);
        Assert.Equal(TrackSource.Sidecar, track.Source);
    }

    [Fact]
    public void Hi_first_is_hindi_and_hi_after_a_language_is_sdh()
    {
        Assert.Equal("hi", Assert.Single(Find("Example Film (1999).hi.srt")).Language);
        Assert.Equal(TrackRole.Sdh, Assert.Single(Find("Example Film (1999).en.hi.srt")).Role);
    }

    [Fact]
    public void Ignores_files_for_other_videos_and_other_extensions()
    {
        Assert.Empty(Find("Example Film (1999) - 2160p.en.srt", "Example Film (1999)-trailer.en.srt", "Example Film (1999).en.nfo", "poster.jpg"));
    }

    [Fact]
    public void VobSub_counts_once_as_pictures()
    {
        var track = Assert.Single(Find("Example Film (1999).en.idx", "Example Film (1999).en.sub"));

        Assert.Equal(TrackFormat.Image, track.Format);
    }

    [Fact]
    public void A_sub_without_an_idx_is_text()
    {
        Assert.Equal(TrackFormat.Text, Assert.Single(Find("Example Film (1999).en.sub")).Format);
    }
}

public class CoverageTests
{
    private static SubtitleTrack Track(string language, TrackRole role = TrackRole.Full, TrackFormat format = TrackFormat.Text, string codec = "subrip") =>
        new(TrackSource.Embedded, language, format, role, codec, "");

    [Fact]
    public void English_text_dialogue_covers() =>
        Assert.Equal(Verdict.Covered, Coverage.Evaluate([Track("ja"), Track("en", TrackRole.Sdh)]));

    [Fact]
    public void English_ASS_alone_is_a_gap_of_its_own()
    {
        Assert.Equal(Verdict.AssOnly, Coverage.Evaluate([Track("en", codec: "ass")]));
        Assert.Equal(Verdict.AssOnly, Coverage.Evaluate([Track("en", codec: "ssa"), Track("en", format: TrackFormat.Image, codec: "hdmv_pgs_subtitle")]));
    }

    [Fact]
    public void An_SRT_beside_the_ASS_covers() =>
        Assert.Equal(Verdict.Covered, Coverage.Evaluate([Track("en", codec: "ass"), new SubtitleTrack(TrackSource.Sidecar, "en", TrackFormat.Text, TrackRole.Full, "srt", "a.en.srt")]));

    [Fact]
    public void English_ASS_signs_alone_stay_signs_only() =>
        Assert.Equal(Verdict.SignsOnly, Coverage.Evaluate([Track("en", TrackRole.SignsSongs, codec: "ass")]));

    [Fact]
    public void English_pictures_alone_are_image_only() =>
        Assert.Equal(Verdict.ImageOnly, Coverage.Evaluate([Track("en", format: TrackFormat.Image)]));

    [Fact]
    public void Signs_and_songs_alone_do_not_cover() =>
        Assert.Equal(Verdict.SignsOnly, Coverage.Evaluate([Track("en", TrackRole.SignsSongs), Track("en", TrackRole.Forced)]));

    [Fact]
    public void An_untagged_dialogue_track_is_unknown() =>
        Assert.Equal(Verdict.Unknown, Coverage.Evaluate([Track("und"), Track("en", TrackRole.SignsSongs)]));

    [Fact]
    public void Other_languages_alone_are_missing()
    {
        Assert.Equal(Verdict.Missing, Coverage.Evaluate([Track("es"), Track("ja")]));
        Assert.Equal(Verdict.Missing, Coverage.Evaluate([]));
    }

    [Fact]
    public void Another_wanted_language_works_the_same_way() =>
        Assert.Equal(Verdict.Covered, Coverage.Evaluate([Track("es")], "es"));
}
