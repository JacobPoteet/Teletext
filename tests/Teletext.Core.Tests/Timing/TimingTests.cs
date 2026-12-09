using System.Text;
using Teletext.Core.Fetching;
using Teletext.Core.Identity;
using Teletext.Core.Processes;
using Teletext.Core.Providers;
using Teletext.Core.Subtitles;
using Teletext.Core.Tests.Fetching;
using Teletext.Core.Tests.Providers;
using Teletext.Core.Tests.Writing;
using Teletext.Core.Timing;
using Teletext.Core.Writing;

namespace Teletext.Core.Tests.Timing;

public class TimingCheckTests
{
    private static List<SrtCue> Cues(params double[] starts) =>
        starts.Select(s => new SrtCue(TimeSpan.FromSeconds(s), TimeSpan.FromSeconds(s + 1), "Line")).ToList();

    [Fact]
    public void A_steady_shift_is_taken_and_reported_with_its_sign()
    {
        var verdict = TimingCheck.Judge(Cues(10, 20, 30), Cues(8.8, 18.8, 28.8), 3600);

        Assert.Equal(AlignOutcome.Shifted, verdict.Outcome);
        Assert.Equal("TIMING SHIFTED -1.2 S", verdict.Word);
    }

    [Fact]
    public void Shifts_under_a_tenth_of_a_second_count_as_in_sync()
    {
        Assert.Equal(AlignOutcome.InSync, TimingCheck.Judge(Cues(10, 20), Cues(10.05, 19.96), 3600).Outcome);
    }

    [Fact]
    public void A_split_cut_is_marked()
    {
        var verdict = TimingCheck.Judge(Cues(10, 20, 30, 40), Cues(10.5, 20.5, 34.5, 44.5), 3600);

        Assert.Equal(AlignOutcome.Shifted, verdict.Outcome);
        Assert.EndsWith("(SPLIT)", verdict.Word);
    }

    [Theory]
    [InlineData(new[] { 10.0, 20.0 }, new[] { 10.5 }, 3600.0, "CUES LOST")]
    [InlineData(new[] { 10.0, 20.0 }, new[] { 700.0, 710.0 }, 3600.0, "SHIFT TOO LARGE")]
    [InlineData(new[] { 10.0, 20.0 }, new[] { 500.0, 510.0 }, 100.0, "OUTSIDE THE VIDEO")]
    [InlineData(new[] { 1.0, 20.0 }, new[] { -2.0, 17.0 }, 3600.0, "OUTSIDE THE VIDEO")]
    public void A_broken_answer_is_refused(double[] before, double[] after, double duration, string reason)
    {
        var verdict = TimingCheck.Judge(Cues(before), Cues(after), duration);

        Assert.Equal(AlignOutcome.Refused, verdict.Outcome);
        Assert.Equal(reason, verdict.Reason);
    }
}

public class AlassAlignerTests
{
    private static readonly byte[] Original = Encoding.UTF8.GetBytes("1\r\n00:00:10,000 --> 00:00:11,000\r\nHello.\r\n\r\n2\r\n00:00:20,000 --> 00:00:21,000\r\nAgain.\r\n\r\n");
    private static readonly byte[] Shifted = Encoding.UTF8.GetBytes("1\r\n00:00:11,500 --> 00:00:12,500\r\nHello.\r\n\r\n2\r\n00:00:21,500 --> 00:00:22,500\r\nAgain.\r\n\r\n");

    [Fact]
    public async Task Runs_alass_on_temp_files_takes_a_sane_shift_and_cleans_up()
    {
        var files = new FakeSubtitleFiles();
        var runner = new AlassRunner(files, Shifted);
        var aligner = new AlassAligner(runner, files, @"C:\Tools\alass-cli.exe", @"C:\Tools\ffmpeg.exe", @"C:\Temp");
        var video = ProviderTests.Episode();

        var result = await aligner.AlignAsync(video, Original, CancellationToken.None);

        Assert.Equal(AlignOutcome.Shifted, result.Verdict.Outcome);
        Assert.Contains("00:00:11,500", Encoding.UTF8.GetString(result.Bytes));
        Assert.Equal(video.Path, runner.Spec!.Arguments[0]);
        Assert.StartsWith(@"C:\Temp\teletext-", runner.Spec.Arguments[1]);
        Assert.Equal(@"C:\Tools\ffmpeg.exe", runner.Spec.Environment!["ALASS_FFMPEG_PATH"]);
        Assert.Empty(files.Files);
    }

    [Fact]
    public async Task A_failed_run_keeps_the_original()
    {
        var files = new FakeSubtitleFiles();
        var aligner = new AlassAligner(new AlassRunner(files, null, exitCode: 1, error: "ffmpeg not found"), files, "alass-cli", "ffmpeg", @"C:\Temp");

        var result = await aligner.AlignAsync(ProviderTests.Episode(), Original, CancellationToken.None);

        Assert.Equal(AlignOutcome.Skipped, result.Verdict.Outcome);
        Assert.Same(Original, result.Bytes);
        Assert.Equal("TIMING NOT CHECKED: FFMPEG NOT FOUND", result.Verdict.Word);
        Assert.Empty(files.Files);
    }

    /// <summary>Stands in for alass: writes <paramref name="output"/> to the third argument.</summary>
    private sealed class AlassRunner(FakeSubtitleFiles files, byte[]? output, int exitCode = 0, string error = "") : IProcessRunner
    {
        public ProcessSpec? Spec { get; private set; }

        public Task<ProcessResult> RunAsync(ProcessSpec spec, CancellationToken cancellationToken)
        {
            Spec = spec;
            if (output is not null)
            {
                files.CreateNew(spec.Arguments[2], output);
            }

            return Task.FromResult(new ProcessResult(exitCode, "", error.Length > 0 ? [error] : []));
        }
    }
}
