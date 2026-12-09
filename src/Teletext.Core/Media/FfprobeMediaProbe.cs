using Teletext.Core.Processes;

namespace Teletext.Core.Media;

public sealed class FfprobeMediaProbe : IMediaProbe
{
    private readonly IProcessRunner _runner;
    private readonly Func<string> _ffprobePath;

    /// <param name="ffprobePath">Asked before each probe, so a tool found or moved later is used.</param>
    public FfprobeMediaProbe(IProcessRunner runner, Func<string> ffprobePath)
    {
        _runner = runner;
        _ffprobePath = ffprobePath;
    }

    public static IReadOnlyList<string> Arguments(string path) =>
        ["-v", "error", "-show_format", "-show_streams", "-of", "json", path];

    public async Task<MediaInfo> ProbeAsync(string path, CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(new ProcessSpec(_ffprobePath(), Arguments(path), CaptureStandardOutput: true), cancellationToken);
        if (result.ExitCode != 0)
        {
            throw ExternalToolException.Exited("ffprobe", result);
        }

        try
        {
            return FfprobeParser.Parse(result.StandardOutput);
        }
        catch (FormatException ex)
        {
            throw new ExternalToolException($"ffprobe output for {path} could not be read: {ex.Message}", ex);
        }
    }
}
