using Teletext.App.Services;
using Teletext.App.ViewModels;
using Teletext.Core.Fetching;
using Teletext.Core.Identity;
using Teletext.Core.Library;
using Teletext.Core.Providers;
using Teletext.Core.Settings;
using Teletext.Core.Subtitles;
using Teletext.Core.Writing;
using Teletext.Theme.Controls;

namespace Teletext.App.Tests;

public class MainViewModelTests
{
    private static readonly LibraryRoot Tv = new(@"X:\TV", LibraryKind.Tv);

    [Fact]
    public async Task With_no_library_it_opens_setup_and_says_so()
    {
        var services = new FakeServices();
        var vm = new MainViewModel(services, (_, _) => { });

        await vm.StartAsync();

        Assert.True(vm.IsSetupOpen);
        Assert.Equal("NO LIBRARY", vm.StatusWord);
        Assert.Equal(0, services.Scans);
    }

    [Fact]
    public async Task Without_ffprobe_it_does_not_scan_and_says_how_to_get_it()
    {
        var services = new FakeServices { Ffprobe = null };
        services.Settings = services.Settings with { Libraries = [Tv] };
        var vm = new MainViewModel(services, (_, _) => { });

        await vm.StartAsync();

        Assert.Equal(0, services.Scans);
        Assert.Contains("WINGET INSTALL GYAN.FFMPEG", vm.PageMessage);
        Assert.Equal(LampState.Active, vm.FfprobeLamp);
    }

    [Fact]
    public async Task A_scan_lists_titles_with_gaps_most_urgent_first_and_counts_them()
    {
        var vm = await Started();

        Assert.Equal(["Mecha", "Alpha"], vm.VisibleTitles.Select(r => r.Name));
        Assert.Equal("A", vm.VisibleTitles[0].Mark);
        Assert.Equal("   3", vm.GapDigits);
        Assert.Equal(" 25", vm.CoveredDigits);
        var ass = vm.GapKinds.Single(k => k.Word == "ASS ONLY");
        Assert.Equal(("  1", LampState.Active), (ass.Digits, ass.Lamp));
        Assert.Equal(LampState.Off, vm.GapKinds.Single(k => k.Word == "IMAGE ONLY").Lamp);
        Assert.Equal("READY", vm.StatusWord);
    }

    [Fact]
    public async Task The_monitor_counts_titles_only_when_a_filter_hides_some()
    {
        var vm = await Started();

        Assert.Equal("", vm.MonitorMessage);
    }

    [Fact]
    public async Task Filters_and_find_narrow_the_list()
    {
        var vm = await Started();

        vm.IsAnime = true;
        Assert.Equal(["Mecha"], vm.VisibleTitles.Select(r => r.Name));

        vm.IsTv = true;
        Assert.Equal(["Alpha"], vm.VisibleTitles.Select(r => r.Name));

        vm.IsAll = true;
        vm.Search = "mec";
        Assert.Equal(["Mecha"], vm.VisibleTitles.Select(r => r.Name));
        Assert.Equal("1 OF 2 TITLES", vm.MonitorMessage);
    }

    [Fact]
    public async Task Picking_a_title_builds_its_page()
    {
        var vm = await Started();

        vm.SelectedTitle = vm.VisibleTitles.Single(r => r.Name == "Alpha");

        var page = Assert.IsType<TitlePageViewModel>(vm.Page);
        Assert.Equal("ALPHA", page.Name);
        var strip = Assert.Single(page.Strips);
        Assert.Equal("S01", strip.Label);
        Assert.Equal([false, true, true], strip.Cells.Select(c => c.IsGap));
        Assert.Equal(["MISSING", "ASS ONLY"], page.Gaps.Select(g => g.VerdictWord));
        Assert.Contains("EN ASS", page.Gaps[1].Detail);
        Assert.Equal("2 OF 3 NEED SUBTITLES", page.Summary);
    }

    [Fact]
    public async Task Rescanning_a_title_keeps_its_page_and_updates_the_counts()
    {
        var services = new FakeServices();
        var vm = await Started(services);
        vm.SelectedTitle = vm.VisibleTitles.Single(r => r.Name == "Alpha");
        services.Rescanned = Title("Alpha", false, Verdict.Covered, Verdict.Covered, Verdict.Covered);

        await vm.RescanTitleAsync();

        Assert.Equal(["Mecha"], vm.VisibleTitles.Select(r => r.Name));
        Assert.Equal("ALPHA", vm.Page?.Name);
        Assert.Equal("0 OF 3 NEED SUBTITLES", vm.Page?.Summary);
        Assert.Equal("   1", vm.GapDigits);
    }

    [Fact]
    public async Task Adding_a_library_in_setup_saves_it_and_scans()
    {
        var services = new FakeServices { Picked = @"X:\Anime" };
        var vm = new MainViewModel(services, (_, _) => { });
        await vm.StartAsync();

        vm.AddTvCommand.Execute(null);
        vm.CloseSetupCommand.Execute(null);
        await services.ScanDone.Task;

        var saved = Assert.Single(services.Settings.Libraries);
        Assert.Equal(new LibraryRoot(@"X:\Anime", LibraryKind.Tv, IsAnime: true), saved);
        Assert.Equal(1, services.Scans);
    }

    [Fact]
    public async Task Closing_setup_without_changes_does_not_rescan()
    {
        var services = new FakeServices();
        var vm = await Started(services);

        vm.OpenSetupCommand.Execute(null);
        vm.CloseSetupCommand.Execute(null);

        Assert.Equal(1, services.Scans);
    }

    [Fact]
    public void Theme_chips_apply_and_save_the_choice()
    {
        var services = new FakeServices();
        var applied = new List<string>();
        var vm = new MainViewModel(services, (p, c) => applied.Add(p + "/" + c));

        vm.IsGreen = true;
        vm.IsGraphite = true;

        Assert.Equal(["Green/Beige", "Green/Graphite"], applied);
        Assert.Equal("Graphite", services.Settings.Chassis);
    }

    [Fact]
    public void The_clock_reads_like_a_teletext_header()
    {
        var vm = new MainViewModel(new FakeServices(), (_, _) => { }, () => new DateTime(2026, 12, 9, 21, 4, 33));

        Assert.Equal("WED 09 DEC 21:04:33", vm.Clock);
    }

    [Fact]
    public async Task Picking_a_gap_opens_the_search_page_with_candidates_best_first()
    {
        var vm = await Started();
        vm.SelectedTitle = vm.VisibleTitles.Single(t => t.Name == "Alpha");

        vm.SelectedGap = vm.Page!.Gaps[0];

        Assert.True(vm.HasSearchPage);
        Assert.False(vm.ShowTitlePage);
        Assert.StartsWith("P889", vm.PageNumber);
        Assert.Equal([" 92", " 41"], vm.SearchPage!.Candidates.Select(c => c.ScoreText));
        Assert.Equal(" 92", vm.MatchDigits);
        Assert.Contains("OPENSUBS 2", vm.SearchPage.Status);
        Assert.True(vm.FetchCommand.CanExecute(null));
        Assert.False(vm.RenameStrayCommand.CanExecute(null));
    }

    [Fact]
    public async Task Fetch_writes_the_pick_then_rescans_the_title_and_arms_undo()
    {
        var services = new FakeServices { Rescanned = Title("Alpha", false, Verdict.Covered, Verdict.Covered, Verdict.AssOnly) };
        var vm = await Started(services);
        vm.SelectedTitle = vm.VisibleTitles.Single(t => t.Name == "Alpha");
        vm.SelectedGap = vm.Page!.Gaps[0];
        Assert.False(vm.UndoCommand.CanExecute(null));

        await vm.FetchAsync();

        Assert.Equal(["Alpha.S01E02.1080p.WEB.h264-NTb"], services.Fetcher.Fetched);
        Assert.False(vm.HasSearchPage);
        Assert.Single(vm.Page!.Gaps);
        Assert.True(vm.UndoCommand.CanExecute(null));
        Assert.Contains("delete", vm.UndoText);

        await vm.UndoAsync();

        Assert.StartsWith("UNDONE", vm.ScanLine);
        Assert.False(vm.UndoCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_queued_fetch_keeps_the_page_open_and_says_why()
    {
        var services = new FakeServices();
        services.Fetcher.Next = new FetchResult(FetchOutcome.Queued, "No downloads left today. Queued");
        var vm = await Started(services);
        vm.SelectedTitle = vm.VisibleTitles.Single(t => t.Name == "Alpha");
        vm.SelectedGap = vm.Page!.Gaps[0];

        await vm.FetchAsync();

        Assert.True(vm.HasSearchPage);
        Assert.Equal("NO DOWNLOADS LEFT TODAY. QUEUED", vm.SearchPage!.Status);
    }

    [Fact]
    public async Task Without_a_provider_the_page_says_where_to_add_one()
    {
        var services = new FakeServices();
        services.Fetcher.HasProviders = false;
        services.Fetcher.DownloadsLeft = null;
        var vm = await Started(services);
        vm.SelectedTitle = vm.VisibleTitles.Single(t => t.Name == "Alpha");

        vm.SelectedGap = vm.Page!.Gaps[0];

        Assert.Empty(vm.SearchPage!.Candidates);
        Assert.Contains("SETUP", vm.SearchPage.Status);
        Assert.Equal("  --", vm.DownloadsDigits);
    }

    [Fact]
    public async Task With_only_the_files_own_track_to_search_an_empty_result_says_where_to_add_a_provider()
    {
        var services = new FakeServices();
        services.Fetcher.Offer.Clear();
        var vm = await Started(services);
        vm.SelectedTitle = vm.VisibleTitles.Single(t => t.Name == "Alpha");

        vm.SelectedGap = vm.Page!.Gaps[0];

        Assert.Equal("NO PROVIDER. ADD ONE IN SETUP", vm.SearchPage!.Status);
    }

    [Fact]
    public async Task Batch_fetches_every_high_scorer_on_the_page_and_sums_up()
    {
        var services = new FakeServices { Rescanned = Title("Alpha", false, Verdict.Covered, Verdict.Covered, Verdict.Covered) };
        var vm = await Started(services);
        vm.SelectedTitle = vm.VisibleTitles.Single(t => t.Name == "Alpha");
        Assert.True(vm.BatchCommand.CanExecute(null));

        await vm.BatchAsync();

        Assert.Equal(2, services.Fetcher.Fetched.Count);
        Assert.Equal("BATCH: 2 WRITTEN", vm.ScanLine);
        Assert.Empty(vm.Page!.Gaps);
        Assert.False(vm.BatchCommand.CanExecute(null));
    }

    [Fact]
    public async Task Skip_takes_a_video_off_the_gaps_and_unskip_brings_it_back()
    {
        var services = new FakeServices();
        var vm = await Started(services);
        vm.SelectedTitle = vm.VisibleTitles.Single(t => t.Name == "Alpha");
        var path = vm.Page!.Gaps[0].Video.Path;
        vm.SelectedGap = vm.Page.Gaps[0];

        vm.SkipCommand.Execute(null);

        Assert.True(services.Skips.Contains(path));
        Assert.False(vm.HasSearchPage);
        Assert.Single(vm.Page!.Gaps);
        Assert.Equal("1 OF 3 NEED SUBTITLES · 1 SKIPPED", vm.Page.Summary);
        Assert.Equal("   2", vm.GapDigits);
        Assert.True(vm.UnskipCommand.CanExecute(null));

        vm.UnskipCommand.Execute(null);

        Assert.Equal(2, vm.Page!.Gaps.Count);
        Assert.Equal(0, services.Skips.Count);
        Assert.False(vm.UnskipCommand.CanExecute(null));
    }

    [Fact]
    public async Task Skips_saved_earlier_apply_to_the_first_scan()
    {
        var services = new FakeServices();
        services.Skips.Add(@"X:\TV\Mecha\Season 01\Mecha - S01E01.mkv");

        var vm = await Started(services);

        Assert.Equal(["Alpha"], vm.VisibleTitles.Select(r => r.Name));
    }

    [Fact]
    public async Task Back_returns_to_the_title_page()
    {
        var vm = await Started();
        vm.SelectedTitle = vm.VisibleTitles.Single(t => t.Name == "Alpha");
        vm.SelectedGap = vm.Page!.Gaps[0];

        vm.BackCommand.Execute(null);

        Assert.False(vm.HasSearchPage);
        Assert.True(vm.ShowTitlePage);
        Assert.Null(vm.SelectedGap);
    }

    [Fact]
    public async Task Changing_a_service_in_setup_saves_it_and_reconnects()
    {
        var services = new FakeServices();
        var vm = await Started(services);
        vm.OpenSetupCommand.Execute(null);

        vm.SonarrUrl = "http://sonarr.local:8989/";
        vm.SonarrApiKey = " key ";
        vm.CloseSetupCommand.Execute(null);

        Assert.Equal(2, services.Fetchers.Count);
        Assert.Equal("http://sonarr.local:8989", services.Settings.Services.SonarrUrl);
        Assert.Equal("key", services.Settings.Services.SonarrApiKey);
        Assert.Equal(LampState.Active, vm.ServiceLamps.Single(l => l.Word == "SONARR").Lamp);
    }

    [Fact]
    public async Task Closing_setup_with_no_service_change_does_not_reconnect()
    {
        var services = new FakeServices();
        var vm = await Started(services);

        vm.OpenSetupCommand.Execute(null);
        vm.CloseSetupCommand.Execute(null);

        Assert.Single(services.Fetchers);
    }

    private static async Task<MainViewModel> Started(FakeServices? services = null)
    {
        services ??= new FakeServices();
        services.Settings = services.Settings with { Libraries = [Tv] };
        var vm = new MainViewModel(services, (_, _) => { });
        await vm.StartAsync();
        return vm;
    }

    internal static TitleCoverage Title(string name, bool anime, params Verdict[] verdicts) => new(
        name,
        name,
        @"X:\TV\" + name,
        LibraryKind.Tv,
        anime,
        verdicts.Select((v, i) => new VideoCoverage(
            $@"X:\TV\{name}\Season 01\{name} - S01E{i + 1:00}.mkv",
            1,
            i + 1,
            $"S01E{i + 1:00}",
            "",
            v,
            v == Verdict.AssOnly ? [new SubtitleTrack(TrackSource.Embedded, "en", TrackFormat.Text, TrackRole.Full, "ass", "")] : [],
            anime ? "ja" : "en")).ToList());
}

internal sealed class FakeServices : IDeckServices
{
    public TeletextSettings Settings { get; set; } = new();

    public string? Ffprobe { get; set; } = @"C:\Tools\ffprobe.exe";

    public string? Picked { get; set; }

    public int Scans { get; private set; }

    public TaskCompletionSource ScanDone { get; } = new();

    public TitleCoverage? Rescanned { get; set; }

    public LibraryReport Report { get; set; } = new(
    [
        MainViewModelTests.Title("Alpha", false, Verdict.Covered, Verdict.Missing, Verdict.AssOnly),
        MainViewModelTests.Title("Mecha", true, Verdict.Missing),
    ]);

    public TeletextSettings LoadSettings() => Settings;

    public SkipList Skips { get; } = new();

    public SkipList LoadSkips() => Skips;

    public void SaveSettings(TeletextSettings settings) => Settings = settings;

    public string? FindFfprobe(TeletextSettings settings) => Ffprobe;

    public string? FindFfmpeg(TeletextSettings settings) => null;

    public string? Alass { get; set; }

    public string? FindAlass(TeletextSettings settings) => Alass;

    public Task<LibraryReport> ScanAsync(TeletextSettings settings, IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        Scans++;
        ScanDone.TrySetResult();
        return Task.FromResult(Report);
    }

    public Task<TitleCoverage> ScanTitleAsync(TeletextSettings settings, LibraryRoot root, string location, CancellationToken cancellationToken) =>
        Task.FromResult(Rescanned ?? throw new InvalidOperationException("No rescan result set"));

    public string? PickFolder(string title) => Picked;

    public void OpenFolder(string path)
    {
    }

    public void Log(string line)
    {
    }

    public FakeFetcher Fetcher { get; set; } = new();

    public List<TeletextSettings> Fetchers { get; } = [];

    public Task<IdentityIndex> LoadCatalogsAsync(TeletextSettings settings, CancellationToken cancellationToken) => Task.FromResult(IdentityIndex.Empty);

    public IFetchService CreateFetcher(TeletextSettings settings)
    {
        Fetchers.Add(settings);
        return Fetcher;
    }
}

internal sealed class FakeFetcher : IFetchService
{
    public bool HasProviders { get; set; } = true;

    public int? DownloadsLeft { get; set; } = 20;

    public int QueueCount { get; set; }

    public List<ScoredCandidate> Offer { get; } =
    [
        new(Candidate("Alpha.S01E02.1080p.WEB.h264-NTb", 23.976), 92, ["SAME GROUP"]),
        new(Candidate("Alpha.S01E02.720p.HDTV.x264-KILLERS", 25), 41, ["OTHER FPS"]),
    ];

    public FetchResult Next { get; set; } = new(FetchOutcome.Written, "");

    public List<string> Fetched { get; } = [];

    public List<LedgerEntry> Ledger { get; } = [];

    public LedgerEntry? LastEntry => Ledger.LastOrDefault(e => !e.IsUndone);

    public IReadOnlyList<LedgerEntry> LastEntries(int count) => Ledger.Where(e => !e.IsUndone).Reverse().Take(count).ToList();

    public bool IsQueued(string videoPath) => false;

    public Task<SearchResult> SearchAsync(VideoIdentity video, CancellationToken cancellationToken) =>
        Task.FromResult(new SearchResult(Offer, [new ProviderStatus(OpenSubtitlesProvider.ProviderName, true, Offer.Count, "")]));

    public Task<FetchResult> FetchAsync(VideoIdentity video, string titleKey, SubtitleCandidate candidate, CancellationToken cancellationToken)
    {
        Fetched.Add(candidate.ReleaseName);
        return Task.FromResult(Record(video.Path, LedgerAction.Wrote));
    }

    public Task<FetchResult> AdoptAsync(VideoIdentity video, string strayPath, CancellationToken cancellationToken) =>
        Task.FromResult(Record(video.Path, LedgerAction.Renamed));

    public Task<UndoResult> UndoAsync(LedgerEntry entry, string? plexRatingKey, CancellationToken cancellationToken)
    {
        Ledger[Ledger.IndexOf(entry)] = entry with { UndoneUtc = DateTime.UtcNow };
        return Task.FromResult(UndoResult.Done);
    }

    public Task<int> DrainQueueAsync(Func<QueuedFetch, VideoIdentity?> resolve, CancellationToken cancellationToken) => Task.FromResult(0);

    private FetchResult Record(string videoPath, LedgerAction action)
    {
        if (Next.Outcome != FetchOutcome.Written)
        {
            return Next;
        }

        var entry = new LedgerEntry(Guid.NewGuid().ToString("N"), DateTime.UtcNow, action, System.IO.Path.ChangeExtension(videoPath, ".en.srt"), null, videoPath, "", "test");
        Ledger.Add(entry);
        return new FetchResult(FetchOutcome.Written, "", entry);
    }

    private static SubtitleCandidate Candidate(string release, double fps) =>
        new(OpenSubtitlesProvider.ProviderName, release, release, false, fps, 100, 8, false, false, false, "someone");
}
