using System.Text;
using Teletext.Core.Fetching;
using Teletext.Core.Identity;
using Teletext.Core.Providers;
using Teletext.Core.Tests.Providers;
using Teletext.Core.Tests.Writing;
using Teletext.Core.Writing;

namespace Teletext.Core.Tests.Fetching;

public class ScoringTests
{
    private static SubtitleCandidate C(string release, bool hash = false, bool hi = false, double? fps = null, int? episode = 1, bool machine = false, int downloads = 0) =>
        new("OpenSubtitles", release, release, hi, fps, downloads, 0, hash, false, machine, "", 1, episode);

    [Fact]
    public void A_hash_match_wins_outright()
    {
        var ranked = Scoring.Rank(ProviderTests.Episode(), [C("The.Bear.S01E01.1080p.HULU.WEB-DL.DDP5.1.H.264-NTb", fps: 23.976), C("anything", hash: true)]);

        Assert.Equal((100, "anything"), (ranked[0].Score, ranked[0].Candidate.ReleaseName));
        Assert.Contains("HASH MATCH", ranked[0].Reasons);
    }

    [Fact]
    public void Group_source_and_frame_rate_lift_a_match_past_auto_accept()
    {
        var best = Scoring.Score(ProviderTests.Episode(), C("The.Bear.S01E01.1080p.HULU.WEB-DL.DDP5.1.H.264-NTb", fps: 23.976))!;

        Assert.True(best.Score >= Scoring.AutoAccept, best.Score.ToString());
        Assert.Equal(["GROUP NTb", "WEB", "HULU", "23.976 FPS"], best.Reasons);
    }

    [Fact]
    public void Another_source_or_frame_rate_sinks_a_candidate()
    {
        var video = ProviderTests.Episode();
        var web = Scoring.Score(video, C("The.Bear.S01E01.1080p.WEB.h264-OTHER"))!;
        var bluray = Scoring.Score(video, C("The.Bear.S01E01.1080p.BluRay.x264-OTHER"))!;
        var pal = Scoring.Score(video, C("The.Bear.S01E01.1080p.WEB.h264-OTHER", fps: 25))!;

        Assert.True(web.Score > bluray.Score);
        Assert.True(web.Score > pal.Score);
        Assert.Contains("BLURAY NOT WEB", bluray.Reasons);
        Assert.Contains("25 FPS NOT 23.976", pal.Reasons);
    }

    [Fact]
    public void Plain_beats_sdh_and_people_beat_machines()
    {
        var video = ProviderTests.Episode();
        var plain = Scoring.Score(video, C("The.Bear.S01E01.WEB-X"))!;

        Assert.True(plain.Score > Scoring.Score(video, C("The.Bear.S01E01.WEB-X", hi: true))!.Score);
        Assert.True(plain.Score > Scoring.Score(video, C("The.Bear.S01E01.WEB-X", machine: true))!.Score + 30);
    }

    [Fact]
    public void Candidates_for_another_episode_drop_out()
    {
        Assert.Null(Scoring.Score(ProviderTests.Episode(), C("The.Bear.S01E02", episode: 2)));
        Assert.Contains("SEASON PACK", Scoring.Score(ProviderTests.Episode(), C("The.Bear.S01.WEB", episode: null))!.Reasons);
    }
}

public sealed class FetchServiceTests : IDisposable
{
    private const string Target = @"X:\TV\The Bear\Season 1\The Bear - S01E01 - System WEBDL-1080p.en.srt";
    private static readonly DateTime Now = new(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "teletext-tests", Guid.NewGuid().ToString("N"));
    private readonly FakeSubtitleFiles _files = new();
    private readonly FakeProvider _limited = new("OpenSubtitles", countsDownloads: true);
    private readonly FakeProvider _free = new("SubDL", countsDownloads: false);
    private readonly FakePlex _plex = new();
    private readonly List<string> _log = [];

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private readonly FakeAligner _aligner = new();

    private FetchService Service(int limit = 20, bool align = false)
    {
        var ledger = new Ledger(Path.Combine(_folder, "ledger.json"), _files, () => Now);
        return new FetchService(
            [_limited, _free],
            new DownloadBudget(Path.Combine(_folder, "budget.json"), limit),
            new FetchQueue(Path.Combine(_folder, "queue.json")),
            new SubtitleWriter(_files, ledger),
            _files,
            ledger,
            _plex,
            _ => "hash",
            _log.Add,
            () => Now,
            align ? _aligner : null);
    }

    [Fact]
    public async Task The_timing_check_runs_on_a_download_and_its_shift_is_written()
    {
        _limited.Bytes = English();
        _aligner.Answer = Encoding.UTF8.GetBytes("1\r\n00:00:03,000 --> 00:00:04,000\r\nShifted.\r\n\r\n");

        var result = await Service(align: true).FetchAsync(ProviderTests.Episode(), "The Bear", C("OpenSubtitles"), CancellationToken.None);

        Assert.Equal("Written. TIMING SHIFTED +2.0 S", result.Message);
        Assert.Contains("Shifted.", Encoding.UTF8.GetString(_files.Files[Target]));
        Assert.Equal(1, _aligner.Calls);
    }

    [Fact]
    public async Task A_hash_match_skips_the_timing_check()
    {
        _limited.Bytes = English();

        var result = await Service(align: true).FetchAsync(ProviderTests.Episode(), "The Bear", C("OpenSubtitles") with { HashMatch = true }, CancellationToken.None);

        Assert.Equal(FetchOutcome.Written, result.Outcome);
        Assert.Equal(0, _aligner.Calls);
    }

    private sealed class FakeAligner : Teletext.Core.Timing.ITimingAligner
    {
        public byte[]? Answer { get; set; }

        public int Calls { get; private set; }

        public Task<Teletext.Core.Timing.AlignResult> AlignAsync(VideoIdentity video, byte[] srt, CancellationToken cancellationToken)
        {
            Calls++;
            var verdict = new Teletext.Core.Timing.AlignVerdict(Teletext.Core.Timing.AlignOutcome.Shifted, TimeSpan.FromSeconds(2), TimeSpan.Zero);
            return Task.FromResult(new Teletext.Core.Timing.AlignResult(Answer ?? srt, verdict));
        }
    }

    private static SubtitleCandidate C(string provider, string key = "1", bool hi = false) => new(provider, key, "The.Bear.S01E01.WEB-NTb", hi, null, 0, 0, false, false, false, "", 1, 1);

    internal static byte[] English(int cues = 40) => Encoding.UTF8.GetBytes(string.Concat(Enumerable.Range(1, cues).Select(i =>
        $"{i}\n00:00:{i:00},000 --> 00:00:{i:00},900\nI don't know what you want from me, but it's not here.\n\n")));

    [Fact]
    public async Task Search_asks_every_provider_with_the_hash_and_survives_one_failing()
    {
        _limited.Found = [C("OpenSubtitles") with { HashMatch = true }];
        _free.Error = new HttpRequestException("down");

        var result = await Service().SearchAsync(ProviderTests.Episode(), CancellationToken.None);

        Assert.Equal("hash", _limited.Hashes.Single());
        Assert.Equal(100, Assert.Single(result.Candidates).Score);
        Assert.Equal([("OpenSubtitles", true), ("SubDL", false)], result.Providers.Select(p => (p.Name, p.Ok)));
    }

    [Fact]
    public async Task Fetch_cleans_writes_records_spends_and_refreshes_plex()
    {
        _limited.Bytes = English();
        var service = Service();

        var result = await service.FetchAsync(ProviderTests.Episode(), "The Bear", C("OpenSubtitles", "77"), CancellationToken.None);

        Assert.Equal(FetchOutcome.Written, result.Outcome);
        Assert.StartsWith("1\r\n00:00:01,000", Encoding.UTF8.GetString(_files.Files[Target]));
        Assert.Equal("OpenSubtitles:77", result.Entry!.Source);
        Assert.Equal(19, service.Budget.Remaining(Now));
        Assert.Equal(["201"], _plex.Refreshed);
    }

    [Fact]
    public async Task A_free_provider_spends_nothing_and_sdh_gets_its_own_name()
    {
        _free.Bytes = English();
        var service = Service();

        await service.FetchAsync(ProviderTests.Episode(), "The Bear", C("SubDL", hi: true), CancellationToken.None);

        Assert.True(_files.Exists(@"X:\TV\The Bear\Season 1\The Bear - S01E01 - System WEBDL-1080p.en.sdh.srt"));
        Assert.Equal(20, service.Budget.Remaining(Now));
    }

    [Fact]
    public async Task With_no_downloads_left_the_pick_waits_in_the_queue()
    {
        var service = Service(limit: 0);

        var result = await service.FetchAsync(ProviderTests.Episode(), "The Bear", C("OpenSubtitles"), CancellationToken.None);

        Assert.Equal(FetchOutcome.Queued, result.Outcome);
        Assert.Equal(0, _limited.Downloads);
        Assert.Equal(1, service.Queue.Count);
    }

    [Fact]
    public async Task A_quota_refusal_marks_the_day_spent_and_queues()
    {
        _limited.Error = new QuotaExceededException("OpenSubtitles", Now.AddHours(6));
        var service = Service();

        var result = await service.FetchAsync(ProviderTests.Episode(), "The Bear", C("OpenSubtitles"), CancellationToken.None);

        Assert.Equal(FetchOutcome.Queued, result.Outcome);
        Assert.Equal(0, service.Budget.Remaining(Now));
        Assert.Equal(20, service.Budget.Remaining(Now.AddHours(6)));
    }

    [Fact]
    public async Task A_file_that_does_not_fit_stays_off_the_share()
    {
        _limited.Bytes = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Range(1, 40).Select(i => $"{i}\n00:00:{i:00},000 --> 00:00:{i:00},900\nNo sé lo que quieres de mí.\n\n")));

        var result = await Service().FetchAsync(ProviderTests.Episode(), "The Bear", C("OpenSubtitles"), CancellationToken.None);

        Assert.Equal((FetchOutcome.Rejected, "NOT ENGLISH"), (result.Outcome, result.Message));
        Assert.Empty(_files.Files);
    }

    [Fact]
    public async Task An_existing_subtitle_saves_the_download()
    {
        _files.Files[Target] = [1];

        var result = await Service().FetchAsync(ProviderTests.Episode(), "The Bear", C("OpenSubtitles"), CancellationToken.None);

        Assert.Equal(FetchOutcome.TargetExists, result.Outcome);
        Assert.Equal(0, _limited.Downloads);
    }

    [Fact]
    public async Task The_queue_drains_while_downloads_last()
    {
        _limited.Bytes = English();
        var service = Service(limit: 1);
        var bear = ProviderTests.Episode();
        var two = bear with { Path = bear.Path.Replace("S01E01 - System", "S01E02 - Hands"), Episode = 2 };
        service.Queue.Add(new QueuedFetch(bear.Path, "The Bear", C("OpenSubtitles"), Now));
        service.Queue.Add(new QueuedFetch(two.Path, "The Bear", C("OpenSubtitles") with { Episode = 2 }, Now));

        var written = await service.DrainQueueAsync(q => q.VideoPath == bear.Path ? bear : two, CancellationToken.None);

        Assert.Equal(1, written);
        Assert.Equal([two.Path], service.Queue.Items.Select(i => i.VideoPath));
    }

    [Fact]
    public async Task Adopting_a_stray_checks_it_then_renames_and_undo_restores()
    {
        var stray = @"X:\TV\The Bear\Season 1\The.Bear.S01E01.1080p.WEB.srt";
        _files.Files[stray] = English();
        var service = Service();

        var result = await service.AdoptAsync(ProviderTests.Episode(), stray, CancellationToken.None);
        Assert.Equal(FetchOutcome.Written, result.Outcome);
        Assert.True(_files.Exists(Target));

        Assert.Equal(UndoResult.Done, await service.UndoAsync(result.Entry!, "201", CancellationToken.None));
        Assert.True(_files.Exists(stray));
        Assert.Equal(["201", "201"], _plex.Refreshed);
    }

    private sealed class FakeProvider(string name, bool countsDownloads) : ISubtitleProvider
    {
        public IReadOnlyList<SubtitleCandidate> Found { get; set; } = [];

        public byte[] Bytes { get; set; } = [];

        public Exception? Error { get; set; }

        public List<string?> Hashes { get; } = [];

        public int Downloads { get; private set; }

        public string Name => name;

        public bool CountsDownloads => countsDownloads;

        public Task<IReadOnlyList<SubtitleCandidate>> SearchAsync(VideoIdentity video, string? movieHash, CancellationToken cancellationToken)
        {
            Hashes.Add(movieHash);
            return Error is null ? Task.FromResult(Found) : Task.FromException<IReadOnlyList<SubtitleCandidate>>(Error);
        }

        public Task<DownloadResult> DownloadAsync(SubtitleCandidate candidate, VideoIdentity video, CancellationToken cancellationToken)
        {
            Downloads++;
            return Error is null ? Task.FromResult(new DownloadResult(Bytes)) : Task.FromException<DownloadResult>(Error);
        }
    }

    private sealed class FakePlex : IPlexRefresher
    {
        public List<string> Refreshed { get; } = [];

        public Task RefreshAsync(string ratingKey, CancellationToken cancellationToken)
        {
            Refreshed.Add(ratingKey);
            return Task.CompletedTask;
        }
    }
}
