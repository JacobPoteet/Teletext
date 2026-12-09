using Teletext.App.Services;
using Teletext.App.ViewModels;
using Teletext.Core.Library;
using Teletext.Core.Settings;
using Teletext.Core.Subtitles;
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
            anime ? "ja" : "en",
            SkipReason.None)).ToList());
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

    public void SaveSettings(TeletextSettings settings) => Settings = settings;

    public string? FindFfprobe(TeletextSettings settings) => Ffprobe;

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
}
