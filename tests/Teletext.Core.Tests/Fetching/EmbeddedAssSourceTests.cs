using System.Text;
using Teletext.Core.Fetching;
using Teletext.Core.Identity;
using Teletext.Core.Library;
using Teletext.Core.Processes;
using Teletext.Core.Providers;
using Teletext.Core.Subtitles;

namespace Teletext.Core.Tests.Fetching;

public class EmbeddedAssSourceTests
{
    private static readonly SubtitleTrack Pgs = new(TrackSource.Embedded, "en", TrackFormat.Image, TrackRole.Full, "hdmv_pgs_subtitle", "");
    private static readonly SubtitleTrack Signs = new(TrackSource.Embedded, "en", TrackFormat.Text, TrackRole.SignsSongs, "ass", "Signs & Songs");
    private static readonly SubtitleTrack FullAss = new(TrackSource.Embedded, "en", TrackFormat.Text, TrackRole.Full, "ass", "Full Subtitles");
    private static readonly SubtitleTrack JapaneseAss = new(TrackSource.Embedded, "ja", TrackFormat.Text, TrackRole.Full, "ass", "");
    private static readonly SubtitleTrack SidecarSrt = new(TrackSource.Sidecar, "es", TrackFormat.Text, TrackRole.Full, "subrip", "");

    private static VideoIdentity Video(params SubtitleTrack[] tracks) => new(
        @"X:\Anime\Mecha\Mecha - S01E02.mkv", LibraryKind.Tv, "Mecha", null, 1, 2, ReleaseName.None, null, MediaIds.None, 1440, 23.976, null, tracks);

    [Fact]
    public async Task Offers_only_full_english_ass_numbered_among_embedded_streams()
    {
        var source = new EmbeddedAssSource(new FakeRunner(""), "ffmpeg");

        var found = await source.SearchAsync(Video(SidecarSrt, Pgs, Signs, JapaneseAss, FullAss), null, CancellationToken.None);

        var only = Assert.Single(found);
        Assert.Equal("s:3", only.Key);
        Assert.Equal("Embedded ASS: Full Subtitles", only.ReleaseName);
        Assert.False(source.CountsDownloads);
    }

    [Fact]
    public async Task Download_reads_the_track_with_ffmpeg_and_returns_srt()
    {
        var runner = new FakeRunner("""
            [Events]
            Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
            Dialogue: 0,0:00:01.00,0:00:02.00,Default,,0,0,0,,Get in.
            Dialogue: 0,0:00:01.00,0:00:02.00,Signs,,0,0,0,,NERV
            """);
        var source = new EmbeddedAssSource(runner, @"C:\Tools\ffmpeg.exe");
        var video = Video(FullAss);
        var candidate = (await source.SearchAsync(video, null, CancellationToken.None))[0];

        var result = await source.DownloadAsync(candidate, video, CancellationToken.None);

        Assert.Equal("1\r\n00:00:01,000 --> 00:00:02,000\r\nGet in.\r\n\r\n", Encoding.UTF8.GetString(result.Bytes));
        Assert.Equal(@"C:\Tools\ffmpeg.exe", runner.Spec!.FileName);
        Assert.Equal(["-nostdin", "-v", "error", "-i", video.Path, "-map", "0:s:0", "-c:s", "ass", "-f", "ass", "-"], runner.Spec.Arguments);
    }

    [Fact]
    public async Task A_failed_ffmpeg_run_throws_with_its_error()
    {
        var source = new EmbeddedAssSource(new FakeRunner("", exitCode: 1, error: "Stream map '0:s:0' matches no streams."), "ffmpeg");
        var video = Video(FullAss);
        var candidate = (await source.SearchAsync(video, null, CancellationToken.None))[0];

        var ex = await Assert.ThrowsAsync<ExternalToolException>(() => source.DownloadAsync(candidate, video, CancellationToken.None));

        Assert.Contains("matches no streams", ex.Message);
    }

    [Fact]
    public void The_files_own_track_outranks_downloads_but_not_a_hash_match()
    {
        var video = Video(FullAss);
        var own = new SubtitleCandidate(EmbeddedAssSource.ProviderName, "s:0", "Embedded ASS: Full", false, 23.976, 0, 0, false, true, false, "");
        var hash = own with { Provider = "OpenSubtitles", Key = "1", ReleaseName = "Mecha.S01E02", HashMatch = true };
        var group = own with { Provider = "OpenSubtitles", Key = "2", ReleaseName = "Mecha.S01E02.1080p.WEB-GRP" };

        var ranked = Scoring.Rank(video, [group, own, hash]);

        Assert.Equal(["1", "s:0", "2"], ranked.Select(r => r.Candidate.Key));
        Assert.True(ranked[1].Score >= Scoring.AutoAccept);
    }

    private sealed class FakeRunner(string stdout, int exitCode = 0, string error = "") : IProcessRunner
    {
        public ProcessSpec? Spec { get; private set; }

        public Task<ProcessResult> RunAsync(ProcessSpec spec, CancellationToken cancellationToken)
        {
            Spec = spec;
            return Task.FromResult(new ProcessResult(exitCode, stdout, error.Length > 0 ? [error] : []));
        }
    }
}
