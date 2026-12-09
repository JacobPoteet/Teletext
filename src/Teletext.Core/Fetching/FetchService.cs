using Teletext.Core.Identity;
using Teletext.Core.Providers;
using Teletext.Core.Subtitles;
using Teletext.Core.Writing;

namespace Teletext.Core.Fetching;

public sealed record ProviderStatus(string Name, bool Ok, int Found, string Error);

public sealed record SearchResult(IReadOnlyList<ScoredCandidate> Candidates, IReadOnlyList<ProviderStatus> Providers);

public enum FetchOutcome
{
    /// <summary>The subtitle is beside the video.</summary>
    Written,

    /// <summary>No downloads left today; the pick waits in the queue.</summary>
    Queued,

    /// <summary>A subtitle already sits at the Plex name.</summary>
    TargetExists,

    /// <summary>The file did not pass <see cref="SubtitleFit"/>, so Teletext kept it off the share.</summary>
    Rejected,

    Failed,
}

public sealed record FetchResult(FetchOutcome Outcome, string Message, LedgerEntry? Entry = null);

/// <summary>What the deck asks of fetching, so its tests run on a fake.</summary>
public interface IFetchService
{
    /// <summary>True when at least one provider is set up.</summary>
    bool HasProviders { get; }

    /// <summary>Downloads left today on the limited provider, or null when none is set up.</summary>
    int? DownloadsLeft { get; }

    int QueueCount { get; }

    bool IsQueued(string videoPath);

    /// <summary>The newest change Teletext made that Undo can still reverse, or null.</summary>
    LedgerEntry? LastEntry { get; }

    /// <summary>The newest <paramref name="count"/> changes that Undo can still reverse.</summary>
    IReadOnlyList<LedgerEntry> LastEntries(int count);

    Task<SearchResult> SearchAsync(VideoIdentity video, CancellationToken cancellationToken);

    Task<FetchResult> FetchAsync(VideoIdentity video, string titleKey, SubtitleCandidate candidate, CancellationToken cancellationToken);

    Task<FetchResult> AdoptAsync(VideoIdentity video, string strayPath, CancellationToken cancellationToken);

    Task<UndoResult> UndoAsync(LedgerEntry entry, string? plexRatingKey, CancellationToken cancellationToken);

    Task<int> DrainQueueAsync(Func<QueuedFetch, VideoIdentity?> resolve, CancellationToken cancellationToken);
}

/// <summary>
/// Searches every provider, ranks what they offer, and puts the chosen subtitle beside the video.
/// Downloads on a limited provider spend the budget, and picks past it wait in the queue.
/// </summary>
public sealed class FetchService(
    IReadOnlyList<ISubtitleProvider> providers,
    DownloadBudget budget,
    FetchQueue queue,
    SubtitleWriter writer,
    ISubtitleFileSystem files,
    Ledger ledger,
    IPlexRefresher? plex,
    Func<string, string?> movieHash,
    Action<string> log,
    Func<DateTime>? utcNow = null,
    Timing.ITimingAligner? aligner = null) : IFetchService
{
    private readonly Func<DateTime> _now = utcNow ?? (() => DateTime.UtcNow);

    public DownloadBudget Budget => budget;

    public FetchQueue Queue => queue;

    public Ledger Ledger => ledger;

    public bool HasProviders => providers.Count > 0;

    public int? DownloadsLeft => providers.Any(p => p.CountsDownloads) ? budget.Remaining(_now()) : null;

    public int QueueCount => queue.Count;

    public bool IsQueued(string videoPath) => queue.Contains(videoPath);

    public LedgerEntry? LastEntry => ledger.Entries.FirstOrDefault(e => !e.IsUndone);

    public IReadOnlyList<LedgerEntry> LastEntries(int count) => ledger.Entries.Where(e => !e.IsUndone).Take(count).ToList();

    public async Task<SearchResult> SearchAsync(VideoIdentity video, CancellationToken cancellationToken)
    {
        var hash = await Task.Run(() => movieHash(video.Path), cancellationToken).ConfigureAwait(false);
        var searches = providers.Select(async p =>
        {
            try
            {
                var found = await p.SearchAsync(video, hash, cancellationToken).ConfigureAwait(false);
                return (Found: found, Status: new ProviderStatus(p.Name, true, found.Count, ""));
            }
            catch (Exception ex) when (ex is HttpRequestException or ProviderAuthException or TaskCanceledException or System.Text.Json.JsonException)
            {
                cancellationToken.ThrowIfCancellationRequested();
                log($"{p.Name} search failed for {Path.GetFileName(video.Path)}: {ex.Message}");
                return (Found: (IReadOnlyList<SubtitleCandidate>)[], Status: new ProviderStatus(p.Name, false, 0, ex.Message));
            }
        });
        var results = await Task.WhenAll(searches).ConfigureAwait(false);
        return new SearchResult(Scoring.Rank(video, results.SelectMany(r => r.Found)), results.Select(r => r.Status).ToList());
    }

    public async Task<FetchResult> FetchAsync(VideoIdentity video, string titleKey, SubtitleCandidate candidate, CancellationToken cancellationToken)
    {
        var provider = providers.FirstOrDefault(p => p.Name == candidate.Provider);
        if (provider is null)
        {
            return new FetchResult(FetchOutcome.Failed, $"{candidate.Provider} is not set up");
        }

        if (files.Exists(SubtitleWriter.PlexName(video.Path, Role(candidate))))
        {
            return new FetchResult(FetchOutcome.TargetExists, "A subtitle already sits there");
        }

        if (provider.CountsDownloads && budget.Remaining(_now()) == 0)
        {
            queue.Add(new QueuedFetch(video.Path, titleKey, candidate, _now()));
            return new FetchResult(FetchOutcome.Queued, $"Queued until {budget.ResetsAt(_now()).ToLocalTime():HH:mm}");
        }

        DownloadResult download;
        try
        {
            download = await provider.DownloadAsync(candidate, video, cancellationToken).ConfigureAwait(false);
        }
        catch (QuotaExceededException ex)
        {
            budget.Exhausted(ex.ResetUtc, _now());
            queue.Add(new QueuedFetch(video.Path, titleKey, candidate, _now()));
            return new FetchResult(FetchOutcome.Queued, $"No downloads left. Queued until {budget.ResetsAt(_now()).ToLocalTime():HH:mm}");
        }
        catch (Exception ex) when (ex is HttpRequestException or ProviderAuthException or InvalidDataException or TaskCanceledException or Processes.ExternalToolException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            log($"{provider.Name} download failed for {Path.GetFileName(video.Path)}: {ex.Message}");
            return new FetchResult(FetchOutcome.Failed, ex.Message);
        }

        if (provider.CountsDownloads)
        {
            budget.Spent(download, _now());
        }

        queue.Remove(video.Path);
        var bytes = SrtFile.Clean(download.Bytes);
        var fit = SubtitleFit.Check(bytes, video.DurationSeconds);
        if (fit != FitVerdict.Fits)
        {
            log($"Rejected {candidate.ReleaseName} for {Path.GetFileName(video.Path)}: {SubtitleFit.Word(fit)}");
            return new FetchResult(FetchOutcome.Rejected, SubtitleFit.Word(fit));
        }

        var timing = "";
        if (aligner is not null && NeedsTimingCheck(candidate))
        {
            var aligned = await aligner.AlignAsync(video, bytes, cancellationToken).ConfigureAwait(false);
            log($"Timing check on {candidate.ReleaseName}: {aligned.Verdict.Word}");
            bytes = aligned.Bytes;
            timing = aligned.Verdict.Word;
        }

        var written = writer.Write(video.Path, bytes, Role(candidate), $"{candidate.Provider}:{candidate.Key}");
        if (written.Outcome != WriteOutcome.Written)
        {
            return new FetchResult(FetchOutcome.TargetExists, "A subtitle already sits there");
        }

        log($"Wrote {written.Target} from {candidate.Provider} ({candidate.ReleaseName})");
        await RefreshAsync(video.PlexRatingKey, cancellationToken).ConfigureAwait(false);
        return new FetchResult(FetchOutcome.Written, timing.Length > 0 ? "Written. " + timing : "Written", written.Entry);
    }

    // A hash match was timed on this very file, and the video's own track came out of it.
    private static bool NeedsTimingCheck(SubtitleCandidate candidate) =>
        !candidate.HashMatch && candidate.Provider != EmbeddedAssSource.ProviderName;

    /// <summary>Renames a stray SRT to the Plex name once it reads as English and fits the video.</summary>
    public async Task<FetchResult> AdoptAsync(VideoIdentity video, string strayPath, CancellationToken cancellationToken)
    {
        if (!files.Exists(strayPath))
        {
            return new FetchResult(FetchOutcome.Failed, "The stray file is gone");
        }

        var fit = SubtitleFit.Check(files.ReadAllBytes(strayPath), video.DurationSeconds);
        if (fit != FitVerdict.Fits)
        {
            return new FetchResult(FetchOutcome.Rejected, SubtitleFit.Word(fit));
        }

        var result = writer.Adopt(video.Path, strayPath);
        if (result.Outcome != WriteOutcome.Written)
        {
            return new FetchResult(result.Outcome == WriteOutcome.TargetExists ? FetchOutcome.TargetExists : FetchOutcome.Failed, result.Outcome.ToString());
        }

        log($"Renamed {strayPath} to {result.Target}");
        await RefreshAsync(video.PlexRatingKey, cancellationToken).ConfigureAwait(false);
        return new FetchResult(FetchOutcome.Written, "Renamed", result.Entry);
    }

    public async Task<UndoResult> UndoAsync(LedgerEntry entry, string? plexRatingKey, CancellationToken cancellationToken)
    {
        var result = ledger.Undo(entry.Id);
        log($"Undo {entry.Path}: {result}");
        if (result == UndoResult.Done)
        {
            await RefreshAsync(plexRatingKey, cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    /// <summary>
    /// Works through the queue while downloads are left. <paramref name="resolve"/> turns a queued
    /// path back into an identity, or null when the video is gone or now covered.
    /// </summary>
    public async Task<int> DrainQueueAsync(Func<QueuedFetch, VideoIdentity?> resolve, CancellationToken cancellationToken)
    {
        var written = 0;
        foreach (var item in queue.Items)
        {
            if (budget.Remaining(_now()) == 0)
            {
                break;
            }

            if (resolve(item) is not { } video)
            {
                queue.Remove(item.VideoPath);
                continue;
            }

            var result = await FetchAsync(video, item.TitleKey, item.Candidate, cancellationToken).ConfigureAwait(false);
            switch (result.Outcome)
            {
                case FetchOutcome.Written:
                    written++;
                    break;
                case FetchOutcome.Queued:
                    return written;
                default:
                    queue.Remove(item.VideoPath);
                    break;
            }
        }

        return written;
    }

    private static TrackRole Role(SubtitleCandidate candidate) => candidate.HearingImpaired ? TrackRole.Sdh : TrackRole.Full;

    private async Task RefreshAsync(string? ratingKey, CancellationToken cancellationToken)
    {
        if (plex is null || ratingKey is null)
        {
            return;
        }

        try
        {
            await plex.RefreshAsync(ratingKey, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            log($"Plex refresh failed for {ratingKey}: {ex.Message}");
        }
    }
}
