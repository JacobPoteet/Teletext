using System.Text;
using Teletext.Core.Subtitles;

namespace Teletext.Core.Tests.Subtitles;

public class SrtFileTests
{
    private const string Sample = "1\n00:00:01,500 --> 00:00:03,000\nHello there.\n\n2\n00:00:04,000 --> 00:00:05,250\n<i>Who are you?</i>\nNobody.\n\n";

    [Fact]
    public void Parses_cues_with_any_line_endings()
    {
        var cues = SrtFile.Parse(Sample.Replace("\n", "\r\n"));

        Assert.Equal(2, cues.Count);
        Assert.Equal(TimeSpan.FromMilliseconds(1500), cues[0].Start);
        Assert.Equal("<i>Who are you?</i>\nNobody.", cues[1].Text);
        Assert.Equal(TimeSpan.FromMilliseconds(5250), SrtFile.LastCueEnd(cues));
    }

    [Fact]
    public void Reads_hours_past_99_and_dot_separated_milliseconds()
    {
        var cue = Assert.Single(SrtFile.Parse("1\n100:00:00.5 --> 100:00:01.25\nLong.\n"));

        Assert.Equal(TimeSpan.FromHours(100) + TimeSpan.FromMilliseconds(500), cue.Start);
        Assert.Equal(TimeSpan.FromHours(100) + TimeSpan.FromMilliseconds(1250), cue.End);
    }

    [Fact]
    public void Decodes_utf16_utf8_and_windows_1252()
    {
        Assert.Equal("Café", SrtFile.Decode(Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes("Café")).ToArray()));
        Assert.Equal("Café", SrtFile.Decode(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes("Café")).ToArray()));
        Assert.Equal("Café", SrtFile.Decode(Encoding.UTF8.GetBytes("Café")));
        Assert.Equal("Café “quoted”", SrtFile.Decode([0x43, 0x61, 0x66, 0xE9, 0x20, 0x93, 0x71, 0x75, 0x6F, 0x74, 0x65, 0x64, 0x94]));
    }

    [Fact]
    public void Clean_drops_ads_and_renumbers_as_utf8_with_crlf()
    {
        var withAd = "1\n00:00:00,100 --> 00:00:01,000\nAdvertise your product or brand here\ncontact www.OpenSubtitles.org today\n\n" + Sample;

        var text = Encoding.UTF8.GetString(SrtFile.Clean(Encoding.UTF8.GetBytes(withAd)));

        Assert.StartsWith("1\r\n00:00:01,500 --> 00:00:03,000\r\nHello there.\r\n\r\n2\r\n", text);
        Assert.DoesNotContain("Advertise", text);
        Assert.Equal(2, SrtFile.Parse(text).Count);
    }

    [Fact]
    public void Tells_english_dialogue_from_other_languages()
    {
        static IReadOnlyList<SrtCue> Cues(string line) =>
            Enumerable.Range(0, 30).Select(i => new SrtCue(TimeSpan.FromSeconds(i), TimeSpan.FromSeconds(i + 1), line)).ToList();

        Assert.True(SrtFile.LooksEnglish(Cues("I don't know what you want from me, but it's not here.")));
        Assert.False(SrtFile.LooksEnglish(Cues("No sé lo que quieres de mí, pero no está aquí.")));
        Assert.False(SrtFile.LooksEnglish(Cues("Ich weiß nicht, was du von mir willst.")));
        Assert.False(SrtFile.LooksEnglish([]));
    }
}
