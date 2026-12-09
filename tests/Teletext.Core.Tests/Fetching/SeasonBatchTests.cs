using Teletext.Core.Fetching;
using Teletext.Core.Identity;
using Teletext.Core.Library;
using Teletext.Core.Providers;
using Teletext.Core.Writing;

namespace Teletext.Core.Tests.Fetching;

public class SeasonBatchTests
{
    private static BatchVideo Video(int episode, params string[] strays) => new(
        new VideoIdentity($@"X:\TV\Show\Show - S01E{episode:00}.mkv", LibraryKind.Tv, "Show", null, 1, episode, ReleaseName.None, null, MediaIds.None, null, null, null),
        $"S01E{episode:00}",
        strays);

    private static ScoredCandidate Pick(string key, int score) =>
        new(new SubtitleCandidate("OpenSubtitles", key, "Show.S01E0x." + key, false, null, 0, 0, false, false, false, ""), score, []);

    [Fact]
    public async Task Renames_strays_takes_high_scores_and_leaves_the_rest()
    {
        var fetcher = new ScriptedFetcher();
        fetcher.Offers[@"X:\TV\Show\Show - S01E02.mkv"] = [Pick("good", 88), Pick("ok", 70)];
        fetcher.Offers[@"X:\TV\Show\Show - S01E03.mkv"] = [Pick("meh", 61)];
        fetcher.Offers[@"X:\TV\Show\Show - S01E04.mkv"] = [];

        var items = await SeasonBatch.RunAsync(fetcher, [Video(1, @"X:\TV\Show\stray.srt"), Video(2), Video(3), Video(4)], "Show", null, CancellationToken.None);

        Assert.Equal(
            [BatchOutcome.Renamed, BatchOutcome.Written, BatchOutcome.LeftForYou, BatchOutcome.LeftForYou],
            items.Select(i => i.Outcome));
        Assert.Equal(["good"], fetcher.Fetched);
        Assert.Equal("BEST SCORE 61", items[2].Detail);
        Assert.Equal("NOTHING FOUND", items[3].Detail);
        Assert.Equal("1 RENAMED · 1 WRITTEN · 2 LEFT FOR YOU", SeasonBatch.Summary(items));
    }

    [Fact]
    public async Task A_rejected_download_gives_way_to_the_next_high_scorer()
    {
        var fetcher = new ScriptedFetcher();
        fetcher.Offers[@"X:\TV\Show\Show - S01E01.mkv"] = [Pick("bad", 95), Pick("good", 85), Pick("low", 50)];
        fetcher.Outcomes["bad"] = new FetchResult(FetchOutcome.Rejected, "NOT ENGLISH");

        var items = await SeasonBatch.RunAsync(fetcher, [Video(1)], "Show", null, CancellationToken.None);

        Assert.Equal(BatchOutcome.Written, items[0].Outcome);
        Assert.Equal(["bad", "good"], fetcher.Fetched);
    }

    [Fact]
    public async Task A_stray_that_does_not_fit_falls_back_to_a_search()
    {
        var fetcher = new ScriptedFetcher { AdoptWorks = false };
        fetcher.Offers[@"X:\TV\Show\Show - S01E01.mkv"] = [Pick("good", 90)];
        fetcher.Outcomes["good"] = new FetchResult(FetchOutcome.Queued, "Queued until 01:00");

        var items = await SeasonBatch.RunAsync(fetcher, [Video(1, @"X:\TV\Show\stray.srt")], "Show", null, CancellationToken.None);

        Assert.Equal(BatchOutcome.Queued, items[0].Outcome);
    }

    [Fact]
    public async Task Every_pick_failing_reports_the_last_reason()
    {
        var fetcher = new ScriptedFetcher();
        fetcher.Offers[@"X:\TV\Show\Show - S01E01.mkv"] = [Pick("a", 90), Pick("b", 89), Pick("c", 88), Pick("d", 87)];
        foreach (var key in new[] { "a", "b", "c", "d" })
        {
            fetcher.Outcomes[key] = new FetchResult(FetchOutcome.Rejected, "Too long");
        }

        var items = await SeasonBatch.RunAsync(fetcher, [Video(1)], "Show", null, CancellationToken.None);

        Assert.Equal((BatchOutcome.Failed, "TOO LONG"), (items[0].Outcome, items[0].Detail));
        Assert.Equal(SeasonBatch.TriesPerVideo, fetcher.Fetched.Count);
    }

    private sealed class ScriptedFetcher : IFetchService
    {
        public Dictionary<string, List<ScoredCandidate>> Offers { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, FetchResult> Outcomes { get; } = [];

        public List<string> Fetched { get; } = [];

        public bool AdoptWorks { get; set; } = true;

        public bool HasProviders => true;

        public int? DownloadsLeft => 20;

        public int QueueCount => 0;

        public LedgerEntry? LastEntry => null;

        public IReadOnlyList<LedgerEntry> LastEntries(int count) => [];

        public bool IsQueued(string videoPath) => false;

        public Task<SearchResult> SearchAsync(VideoIdentity video, CancellationToken cancellationToken) =>
            Task.FromResult(new SearchResult(Offers.GetValueOrDefault(video.Path) ?? [], []));

        public Task<FetchResult> FetchAsync(VideoIdentity video, string titleKey, SubtitleCandidate candidate, CancellationToken cancellationToken)
        {
            Fetched.Add(candidate.Key);
            return Task.FromResult(Outcomes.GetValueOrDefault(candidate.Key) ?? new FetchResult(FetchOutcome.Written, "Written"));
        }

        public Task<FetchResult> AdoptAsync(VideoIdentity video, string strayPath, CancellationToken cancellationToken) =>
            Task.FromResult(AdoptWorks ? new FetchResult(FetchOutcome.Written, "") : new FetchResult(FetchOutcome.Rejected, "TOO LONG"));

        public Task<UndoResult> UndoAsync(LedgerEntry entry, string? plexRatingKey, CancellationToken cancellationToken) => Task.FromResult(UndoResult.Done);

        public Task<int> DrainQueueAsync(Func<QueuedFetch, VideoIdentity?> resolve, CancellationToken cancellationToken) => Task.FromResult(0);
    }
}
