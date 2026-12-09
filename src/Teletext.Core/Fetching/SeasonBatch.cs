using System.Globalization;
using Teletext.Core.Identity;

namespace Teletext.Core.Fetching;

/// <summary>One gap a batch works on: who it is, its code for the deck, and any stray SRT beside it.</summary>
public sealed record BatchVideo(VideoIdentity Identity, string Code, IReadOnlyList<string> Strays);

public enum BatchOutcome
{
    Renamed,
    Written,
    Queued,

    /// <summary>Nothing scored high enough to take without asking.</summary>
    LeftForYou,
    Failed,
}

public sealed record BatchItem(string VideoPath, string Code, BatchOutcome Outcome, string Detail);

/// <summary>
/// Fills a title's gaps without asking, as far as it safely can. A stray SRT is renamed first,
/// since it costs nothing. Otherwise the best candidate is fetched when it clears
/// <see cref="Scoring.AutoAccept"/>; a pick past the daily limit joins the queue. A download that
/// fails the fit check gives way to the next candidate above the mark, at most
/// <see cref="TriesPerVideo"/> in all. Anything below the mark is left for Jacob to pick.
/// </summary>
public static class SeasonBatch
{
    public const int TriesPerVideo = 3;

    public static async Task<IReadOnlyList<BatchItem>> RunAsync(
        IFetchService fetcher,
        IReadOnlyList<BatchVideo> videos,
        string titleKey,
        IProgress<BatchItem>? progress,
        CancellationToken cancellationToken)
    {
        var done = new List<BatchItem>();
        foreach (var video in videos)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var item = await OneAsync(fetcher, video, titleKey, cancellationToken).ConfigureAwait(false);
            done.Add(item);
            progress?.Report(item);
        }

        return done;
    }

    /// <summary>Counts by outcome for the deck: <c>4 WRITTEN · 1 RENAMED · 5 LEFT FOR YOU</c>.</summary>
    public static string Summary(IEnumerable<BatchItem> items) =>
        string.Join(" · ", items.GroupBy(i => i.Outcome).OrderBy(g => g.Key).Select(g =>
            string.Create(CultureInfo.InvariantCulture, $"{g.Count()} {Word(g.Key)}")));

    public static string Word(BatchOutcome outcome) => outcome switch
    {
        BatchOutcome.Renamed => "RENAMED",
        BatchOutcome.Written => "WRITTEN",
        BatchOutcome.Queued => "QUEUED",
        BatchOutcome.LeftForYou => "LEFT FOR YOU",
        _ => "FAILED",
    };

    private static async Task<BatchItem> OneAsync(IFetchService fetcher, BatchVideo video, string titleKey, CancellationToken cancellationToken)
    {
        BatchItem Item(BatchOutcome outcome, string detail) => new(video.Identity.Path, video.Code, outcome, detail);

        foreach (var stray in video.Strays)
        {
            var adopted = await fetcher.AdoptAsync(video.Identity, stray, cancellationToken).ConfigureAwait(false);
            if (adopted.Outcome == FetchOutcome.Written)
            {
                return Item(BatchOutcome.Renamed, Path.GetFileName(stray));
            }
        }

        var search = await fetcher.SearchAsync(video.Identity, cancellationToken).ConfigureAwait(false);
        var picks = search.Candidates.Where(c => c.Score >= Scoring.AutoAccept).Take(TriesPerVideo).ToList();
        if (picks.Count == 0)
        {
            var best = search.Candidates.FirstOrDefault();
            return Item(BatchOutcome.LeftForYou, best is null ? "NOTHING FOUND" : string.Create(CultureInfo.InvariantCulture, $"BEST SCORE {best.Score}"));
        }

        var why = "";
        foreach (var pick in picks)
        {
            var result = await fetcher.FetchAsync(video.Identity, titleKey, pick.Candidate, cancellationToken).ConfigureAwait(false);
            switch (result.Outcome)
            {
                case FetchOutcome.Written:
                    return Item(BatchOutcome.Written, pick.Candidate.ReleaseName);
                case FetchOutcome.Queued:
                    return Item(BatchOutcome.Queued, pick.Candidate.ReleaseName);
                case FetchOutcome.TargetExists:
                    return Item(BatchOutcome.Failed, "A SUBTITLE ALREADY SITS THERE");
                default:
                    why = result.Message.ToUpperInvariant();
                    break;
            }
        }

        return Item(BatchOutcome.Failed, why);
    }
}
