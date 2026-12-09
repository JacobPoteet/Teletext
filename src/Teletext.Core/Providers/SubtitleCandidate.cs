using Teletext.Core.Identity;

namespace Teletext.Core.Providers;

/// <summary>One subtitle file a provider offers for a video.</summary>
/// <param name="Provider">The provider's <see cref="ISubtitleProvider.Name"/>.</param>
/// <param name="Key">What the provider needs to download it: a file id, or a path on its download host.</param>
/// <param name="HashMatch">The provider matched it to this exact file by hash, the strongest signal there is.</param>
/// <param name="MachineTranslated">Made by a translation engine, not a person.</param>
public sealed record SubtitleCandidate(
    string Provider,
    string Key,
    string ReleaseName,
    bool HearingImpaired,
    double? FrameRate,
    int Downloads,
    double Rating,
    bool HashMatch,
    bool Trusted,
    bool MachineTranslated,
    string Uploader,
    int? Season = null,
    int? Episode = null)
{
    public ReleaseName Release => Identity.ReleaseName.Parse(ReleaseName);
}

/// <summary>A subtitle site. Tests run against fakes, and a dead site costs one adapter.</summary>
public interface ISubtitleProvider
{
    string Name { get; }

    /// <summary>True when downloads count against a daily limit, as on OpenSubtitles.</summary>
    bool CountsDownloads { get; }

    /// <summary>English candidates for the video. Searches are free on every provider.</summary>
    /// <param name="movieHash">The OpenSubtitles hash of the file, or null when it could not be read.</param>
    Task<IReadOnlyList<SubtitleCandidate>> SearchAsync(VideoIdentity video, string? movieHash, CancellationToken cancellationToken);

    /// <summary>The SRT file's bytes, unzipped when the provider serves archives.</summary>
    Task<DownloadResult> DownloadAsync(SubtitleCandidate candidate, VideoIdentity video, CancellationToken cancellationToken);
}

/// <param name="Remaining">Downloads left today, when the provider says. Null for providers without a limit.</param>
/// <param name="ResetUtc">When the provider's count resets, when it says.</param>
public sealed record DownloadResult(byte[] Bytes, int? Remaining = null, DateTime? ResetUtc = null);

/// <summary>The provider refused a download because today's allowance is spent.</summary>
public sealed class QuotaExceededException(string provider, DateTime? resetUtc)
    : Exception($"{provider}: no downloads left today")
{
    public string Provider { get; } = provider;

    public DateTime? ResetUtc { get; } = resetUtc;
}

/// <summary>A provider rejected the account details or key in settings.</summary>
public sealed class ProviderAuthException(string provider, string message) : Exception($"{provider}: {message}")
{
    public string Provider { get; } = provider;
}
