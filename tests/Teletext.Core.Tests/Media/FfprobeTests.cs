using Teletext.Core.Media;
using Teletext.Core.Processes;
using Teletext.Core.Tests.Support;

namespace Teletext.Core.Tests.Media;

public class FfprobeParserTests
{
    // An anime BD remux: Japanese default audio, English dub, full English ASS, signs track, PGS.
    private const string AnimeJson = """
        {
          "streams": [
            { "index": 0, "codec_type": "video", "codec_name": "hevc", "width": 1920, "height": 1080,
              "avg_frame_rate": "24000/1001", "color_transfer": "bt709", "disposition": { "default": 1 } },
            { "index": 1, "codec_type": "audio", "codec_name": "flac", "tags": { "language": "jpn" }, "disposition": { "default": 1 } },
            { "index": 2, "codec_type": "audio", "codec_name": "aac", "tags": { "language": "eng" }, "disposition": { "default": 0 } },
            { "index": 3, "codec_type": "subtitle", "codec_name": "ass", "tags": { "language": "eng", "title": "Full Subtitles" }, "disposition": { "default": 1 } },
            { "index": 4, "codec_type": "subtitle", "codec_name": "ass", "tags": { "LANGUAGE": "eng", "title": "Signs & Songs" }, "disposition": { "forced": 1 } },
            { "index": 5, "codec_type": "subtitle", "codec_name": "hdmv_pgs_subtitle", "tags": { "language": "eng" }, "disposition": { "hearing_impaired": 1 } },
            { "index": 6, "codec_type": "attachment", "codec_name": "ttf", "tags": { "filename": "font.ttf" } }
          ],
          "format": { "filename": "X:\\Anime\\Show\\Show - S01E01.mkv", "format_name": "matroska,webm", "duration": "1420.5", "size": "1500000000" }
        }
        """;

    [Fact]
    public void Reads_subtitle_tags_and_dispositions()
    {
        var info = FfprobeParser.Parse(AnimeJson);
        var subs = info.SubtitleStreams.ToList();

        Assert.Equal(3, subs.Count);
        Assert.Equal(("eng", "Full Subtitles", true, false), (subs[0].Language, subs[0].Title, subs[0].IsDefault, subs[0].IsForced));
        Assert.True(subs[1].IsForced);
        Assert.Equal("eng", subs[1].Language);
        Assert.True(subs[2].IsHearingImpaired);
        Assert.Equal(1420.5, info.DurationSeconds);
    }

    [Fact]
    public void Main_audio_is_the_default_track()
    {
        Assert.Equal("jpn", FfprobeParser.Parse(AnimeJson).MainAudio?.Language);
    }

    [Fact]
    public void Main_audio_falls_back_to_the_first_track()
    {
        var info = FfprobeParser.Parse("""{ "streams": [ { "index": 0, "codec_type": "audio", "tags": { "language": "fre" } }, { "index": 1, "codec_type": "audio", "tags": { "language": "eng" } } ] }""");

        Assert.Equal("fre", info.MainAudio?.Language);
    }

    [Fact]
    public void Flags_hdr_transfers()
    {
        var info = FfprobeParser.Parse("""{ "streams": [ { "index": 0, "codec_type": "video", "width": 3840, "height": 2160, "color_transfer": "smpte2084" } ] }""");

        Assert.True(info.VideoStreams.Single().IsHdr);
    }

    [Fact]
    public void Rejects_text_that_is_not_json() => Assert.Throws<FormatException>(() => FfprobeParser.Parse("not json"));
}

public class FfprobeMediaProbeTests
{
    [Fact]
    public async Task Runs_ffprobe_with_json_output_and_parses_it()
    {
        var runner = new FakeProcessRunner();
        runner.StandardOutputLines.Add("""{ "streams": [], "format": { "duration": "60" } }""");
        var probe = new FfprobeMediaProbe(runner, () => @"C:\Tools\ffprobe.exe");

        var info = await probe.ProbeAsync(@"X:\TV\a.mkv", CancellationToken.None);

        Assert.Equal(60, info.DurationSeconds);
        var call = Assert.Single(runner.Calls);
        Assert.Equal(@"C:\Tools\ffprobe.exe", call.FileName);
        Assert.Equal(@"X:\TV\a.mkv", call.Arguments[^1]);
        Assert.True(call.CaptureStandardOutput);
    }

    [Fact]
    public async Task A_failed_probe_throws_with_the_exit_code()
    {
        var runner = new FakeProcessRunner { ExitCode = 1 };
        runner.StandardErrorLines.Add("Invalid data found when processing input");
        var probe = new FfprobeMediaProbe(runner, () => "ffprobe");

        var ex = await Assert.ThrowsAsync<ExternalToolException>(() => probe.ProbeAsync(@"X:\TV\a.mkv", CancellationToken.None));

        Assert.Contains("Invalid data", ex.Message);
    }
}
