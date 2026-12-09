using System.Globalization;
using System.Text;
using Teletext.Core.Identity;
using Teletext.Core.Processes;
using Teletext.Core.Providers;
using Teletext.Core.Subtitles;

namespace Teletext.Core.Fetching;

/// <summary>
/// The English ASS track already inside the video, offered as a candidate. ffmpeg reads the track
/// and Teletext keeps the dialogue as SRT. It costs no download and its timing matches the file,
/// but styling and positioned signs are lost. The video is only read.
/// </summary>
public sealed class EmbeddedAssSource(IProcessRunner runner, string ffmpegPath) : ISubtitleProvider
{
    public const string ProviderName = "This file";

    public string Name => ProviderName;

    public bool CountsDownloads => false;

    public Task<IReadOnlyList<SubtitleCandidate>> SearchAsync(VideoIdentity video, string? movieHash, CancellationToken cancellationToken)
    {
        var found = new List<SubtitleCandidate>();
        var embedded = video.EmbeddedTracks;
        for (var i = 0; i < embedded.Count; i++)
        {
            var track = embedded[i];
            if (track.IsStyled && track.HasDialogue && track.Language == Language.English)
            {
                var label = track.Label.Length > 0 ? track.Label : string.Create(CultureInfo.InvariantCulture, $"track {i + 1}");
                found.Add(new SubtitleCandidate(
                    ProviderName,
                    string.Create(CultureInfo.InvariantCulture, $"s:{i}"),
                    $"Embedded {track.Codec.ToUpperInvariant()}: {label}",
                    track.Role == TrackRole.Sdh,
                    video.FrameRate,
                    0,
                    0,
                    false,
                    true,
                    false,
                    ""));
            }
        }

        return Task.FromResult<IReadOnlyList<SubtitleCandidate>>(found);
    }

    public async Task<DownloadResult> DownloadAsync(SubtitleCandidate candidate, VideoIdentity video, CancellationToken cancellationToken)
    {
        var spec = new ProcessSpec(
            ffmpegPath,
            ["-nostdin", "-v", "error", "-i", video.Path, "-map", "0:" + candidate.Key, "-c:s", "ass", "-f", "ass", "-"],
            CaptureStandardOutput: true);
        var result = await runner.RunAsync(spec, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            throw ExternalToolException.Exited("ffmpeg", result);
        }

        var cues = AssFile.ToSrtCues(result.StandardOutput);
        return new DownloadResult(Encoding.UTF8.GetBytes(SrtFile.Format(cues)), null, null);
    }
}
