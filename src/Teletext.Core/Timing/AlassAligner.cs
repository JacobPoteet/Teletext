using System.Globalization;
using Teletext.Core.Identity;
using Teletext.Core.Processes;
using Teletext.Core.Subtitles;
using Teletext.Core.Writing;

namespace Teletext.Core.Timing;

/// <summary>
/// Runs alass (github.com/kaegi/alass) against the video's audio. The SRT goes through two temp
/// files in <paramref name="tempFolder"/>, never on the share; the video is only read. alass finds
/// ffmpeg through <c>ALASS_FFMPEG_PATH</c>.
/// </summary>
public sealed class AlassAligner(IProcessRunner runner, ISubtitleFileSystem files, string alassPath, string ffmpegPath, string tempFolder) : ITimingAligner
{
    public async Task<AlignResult> AlignAsync(VideoIdentity video, byte[] srt, CancellationToken cancellationToken)
    {
        var stamp = Guid.NewGuid().ToString("N");
        var input = Path.Combine(tempFolder, $"teletext-{stamp}-in.srt");
        var output = Path.Combine(tempFolder, $"teletext-{stamp}-out.srt");
        try
        {
            files.CreateNew(input, srt);
            var ffprobe = Path.Combine(Path.GetDirectoryName(ffmpegPath) ?? "", "ffprobe.exe");
            var spec = new ProcessSpec(
                alassPath,
                [video.Path, input, output],
                Environment: new Dictionary<string, string> { ["ALASS_FFMPEG_PATH"] = ffmpegPath, ["ALASS_FFPROBE_PATH"] = ffprobe });
            var result = await runner.RunAsync(spec, cancellationToken).ConfigureAwait(false);
            if (result.ExitCode != 0 || !files.Exists(output))
            {
                var why = result.StandardErrorTail.Count > 0 ? result.StandardErrorTail[^1] : string.Create(CultureInfo.InvariantCulture, $"EXIT {result.ExitCode}");
                return new AlignResult(srt, new AlignVerdict(AlignOutcome.Skipped, TimeSpan.Zero, TimeSpan.Zero, why.ToUpperInvariant()));
            }

            var aligned = files.ReadAllBytes(output);
            var before = SrtFile.Parse(SrtFile.Decode(srt));
            var after = SrtFile.Parse(SrtFile.Decode(aligned));
            var verdict = TimingCheck.Judge(before, after, video.DurationSeconds);
            return new AlignResult(verdict.Outcome == AlignOutcome.Shifted ? SrtFile.Clean(aligned) : srt, verdict);
        }
        catch (ExternalToolException ex)
        {
            return new AlignResult(srt, new AlignVerdict(AlignOutcome.Skipped, TimeSpan.Zero, TimeSpan.Zero, ex.Message.ToUpperInvariant()));
        }
        finally
        {
            foreach (var path in new[] { input, output })
            {
                if (files.Exists(path))
                {
                    files.Delete(path);
                }
            }
        }
    }
}
