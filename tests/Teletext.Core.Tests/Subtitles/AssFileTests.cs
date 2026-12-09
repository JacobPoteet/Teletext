using Teletext.Core.Subtitles;

namespace Teletext.Core.Tests.Subtitles;

public class AssFileTests
{
    private const string Header = """
        [Script Info]
        ScriptType: v4.00+

        [V4+ Styles]
        Format: Name, Fontname, Fontsize
        Style: Default,Arial,20
        Style: Signs,Arial,20

        [Events]
        Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text

        """;

    [Fact]
    public void Keeps_dialogue_and_drops_styling()
    {
        var cues = AssFile.ToSrtCues(Header + """
            Dialogue: 0,0:00:01.50,0:00:03.00,Default,,0,0,0,,{\i1}Where are you going,{\i0} Shinji?
            Dialogue: 0,0:01:02.05,0:01:04.10,Default,Misato,0,0,0,,Get in the robot.\NNow.
            """);

        Assert.Equal(2, cues.Count);
        Assert.Equal(new SrtCue(TimeSpan.FromSeconds(1.5), TimeSpan.FromSeconds(3), "Where are you going, Shinji?"), cues[0]);
        Assert.Equal("Get in the robot.\nNow.", cues[1].Text);
        Assert.Equal(TimeSpan.FromMilliseconds(62_050), cues[1].Start);
    }

    [Theory]
    [InlineData("Dialogue: 0,0:00:01.00,0:00:02.00,Signs,,0,0,0,,NERV HQ")]
    [InlineData("Dialogue: 0,0:00:01.00,0:00:02.00,OP,,0,0,0,,Zankoku na tenshi")]
    [InlineData("Dialogue: 0,0:00:01.00,0:00:02.00,ED-Romaji,,0,0,0,,Fly me to the moon")]
    [InlineData("Dialogue: 0,0:00:01.00,0:00:02.00,Default,Sign,0,0,0,,Exit")]
    [InlineData("Dialogue: 0,0:00:01.00,0:00:02.00,Default,,0,0,0,,{\\pos(320,50)}Tokyo-3")]
    [InlineData("Dialogue: 0,0:00:01.00,0:00:02.00,Default,,0,0,0,,{\\move(1,2,3,4)}Sliding text")]
    [InlineData("Dialogue: 0,0:00:01.00,0:00:02.00,Default,,0,0,0,,{\\p1}m 0 0 l 100 0 100 100{\\p0}")]
    [InlineData("Dialogue: 0,0:00:01.00,0:00:02.00,Default,,0,0,0,,{\\k20}Ka{\\k30}ra")]
    [InlineData("Dialogue: 0,0:00:01.00,0:00:02.00,Default,,0,0,0,Scroll up;10;20,Moving")]
    [InlineData("Comment: 0,0:00:01.00,0:00:02.00,Default,,0,0,0,,Translator note")]
    public void Drops_signs_songs_and_placed_lines(string line) => Assert.Empty(AssFile.ToSrtCues(Header + line));

    [Fact]
    public void Lines_shown_together_become_one_cue_in_time_order()
    {
        var cues = AssFile.ToSrtCues(Header + """
            Dialogue: 0,0:00:05.00,0:00:06.00,Default,,0,0,0,,Later.
            Dialogue: 0,0:00:01.00,0:00:02.00,Default,,0,0,0,,First speaker.
            Dialogue: 1,0:00:01.00,0:00:02.00,Default,,0,0,0,,Second speaker.
            """);

        Assert.Equal(["First speaker.\nSecond speaker.", "Later."], cues.Select(c => c.Text));
    }

    [Fact]
    public void Reads_a_reordered_format_line_and_commas_in_text()
    {
        var cues = AssFile.ToSrtCues("""
            [Events]
            Format: Start, End, Style, Text
            Dialogue: 0:00:01.00,0:00:02.00,Default,Well, well, well.
            """);

        Assert.Equal("Well, well, well.", Assert.Single(cues).Text);
    }

    [Fact]
    public void A_character_called_Ed_keeps_his_lines()
    {
        var cues = AssFile.ToSrtCues(Header + "Dialogue: 0,0:00:01.00,0:00:02.00,Default,Ed,0,0,0,,Brother!");

        Assert.Equal("Brother!", Assert.Single(cues).Text);
    }

    [Fact]
    public void An_an8_line_at_the_top_is_still_dialogue()
    {
        var cues = AssFile.ToSrtCues(Header + "Dialogue: 0,0:00:01.00,0:00:02.00,Default,,0,0,0,,{\\an8}Over here!");

        Assert.Equal("Over here!", Assert.Single(cues).Text);
    }
}
