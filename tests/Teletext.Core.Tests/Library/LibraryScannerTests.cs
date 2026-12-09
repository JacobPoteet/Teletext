using Teletext.Core.Library;
using Teletext.Core.Media;
using Teletext.Core.Subtitles;

namespace Teletext.Core.Tests.Library;

public class LibraryScannerTests
{
    private readonly FakeLibraryDisk _disk = new();
    private readonly CountingProbe _probe = new();
    private readonly ProbeCache _cache = new();

    private static readonly LibraryRoot Tv = new(@"X:\TV", LibraryKind.Tv);
    private static readonly LibraryRoot Films = new(@"X:\Films", LibraryKind.Film);
    private static readonly LibraryRoot Anime = new(@"X:\Anime", LibraryKind.Tv, IsAnime: true);

    private LibraryScanner Scanner() => new(_disk, _probe, _cache);

    private void Video(string path, MediaInfo? info)
    {
        _disk.AddFile(path, 1_000_000);
        if (info is not null)
        {
            _probe.Results[path] = info;
        }
    }

    [Fact]
    public async Task A_sidecar_that_covers_saves_the_probe()
    {
        Video(@"X:\TV\Show\Season 01\Show - S01E01.mkv", Probes.Plain());
        _disk.AddFile(@"X:\TV\Show\Season 01\Show - S01E01.en.srt", 40_000);

        var title = await Scanner().ScanTitleAsync(Tv, @"X:\TV\Show", CancellationToken.None);

        var video = Assert.Single(title.Videos);
        Assert.Equal(Verdict.Covered, video.Verdict);
        Assert.Empty(_probe.Calls);
    }

    [Fact]
    public async Task Embedded_tracks_decide_when_no_sidecar_covers()
    {
        Video(@"X:\TV\Show\Season 01\Show - S01E01.mkv", Probes.Plain(Probes.Sub("subrip", "eng")));
        Video(@"X:\TV\Show\Season 01\Show - S01E02.mkv", Probes.Plain(Probes.Sub("hdmv_pgs_subtitle", "eng")));
        Video(@"X:\TV\Show\Season 01\Show - S01E03.mkv", Probes.Plain(Probes.Sub("subrip", "spa")));

        var title = await Scanner().ScanTitleAsync(Tv, @"X:\TV\Show", CancellationToken.None);

        Assert.Equal([Verdict.Covered, Verdict.ImageOnly, Verdict.Missing], title.Videos.Select(v => v.Verdict));
        Assert.Equal(["S01E01", "S01E02", "S01E03"], title.Videos.Select(v => v.Code));
        Assert.Equal(2, title.GapCount);
    }

    [Fact]
    public async Task An_unchanged_file_is_probed_once()
    {
        Video(@"X:\TV\Show\Season 01\Show - S01E01.mkv", Probes.Plain());
        var scanner = Scanner();

        await scanner.ScanTitleAsync(Tv, @"X:\TV\Show", CancellationToken.None);
        await scanner.ScanTitleAsync(Tv, @"X:\TV\Show", CancellationToken.None);

        Assert.Single(_probe.Calls);
    }

    [Fact]
    public async Task A_failed_probe_lists_the_video_as_missing_with_the_reason_and_is_tried_again()
    {
        Video(@"X:\TV\Show\Season 01\Show - S01E01.mkv", null);
        var scanner = Scanner();

        var title = await scanner.ScanTitleAsync(Tv, @"X:\TV\Show", CancellationToken.None);
        await scanner.ScanTitleAsync(Tv, @"X:\TV\Show", CancellationToken.None);

        var video = Assert.Single(title.Videos);
        Assert.Equal(Verdict.Missing, video.Verdict);
        Assert.Contains("ffprobe", video.ProbeError);
        Assert.Equal(2, _probe.Calls.Count);
    }

    [Fact]
    public async Task UHD_HDR_films_are_scanned_like_any_other()
    {
        Video(@"X:\Films\Big Film (2020)\Big Film (2020) - 2160p.mkv", Probes.Plain(width: 3840, height: 1600, transfer: "smpte2084"));
        Video(@"X:\Films\Big Film (2020)\Big Film (2020) - 1080p.mkv", Probes.Plain());

        var title = await Scanner().ScanTitleAsync(Films, @"X:\Films\Big Film (2020)", CancellationToken.None);

        Assert.Equal("film:Big Film (2020)", title.Key);
        Assert.Equal(["1080p", "2160p"], title.Videos.Select(v => v.Code).Order());
        Assert.Equal(2, title.GapCount);
    }

    [Fact]
    public async Task A_film_with_a_release_named_srt_lists_it_as_a_stray()
    {
        Video(@"X:\Films\Iron Man 3 (2013)\Iron Man 3 (2013) [Bluray-1080p].mp4", Probes.Plain());
        _disk.AddFile(@"X:\Films\Iron Man 3 (2013)\Iron.Man.3.2013.1080p.BluRay.x264.YIFY.srt", 90_000);
        _disk.AddFile(@"X:\Films\Iron Man 3 (2013)\Iron.Man.3.2013.Spanish.srt", 90_000);

        var title = await Scanner().ScanTitleAsync(Films, @"X:\Films\Iron Man 3 (2013)", CancellationToken.None);

        var video = Assert.Single(title.Videos);
        Assert.Equal(Verdict.Missing, video.Verdict);
        Assert.True(video.HasStray);
        Assert.Equal([@"X:\Films\Iron Man 3 (2013)\Iron.Man.3.2013.1080p.BluRay.x264.YIFY.srt"], video.StrayFiles);
    }

    [Fact]
    public async Task Subs_folders_offer_the_english_file_first()
    {
        Video(@"X:\Films\Marnie (2014)\Marnie (2014) [Bluray-1080p].mp4", Probes.Plain());
        _disk.AddFile(@"X:\Films\Marnie (2014)\Subs\French.srt", 90_000);
        _disk.AddFile(@"X:\Films\Marnie (2014)\Subs\2_Forced.srt", 9_000);
        _disk.AddFile(@"X:\Films\Marnie (2014)\Subs\English.srt", 90_000);

        var title = await Scanner().ScanTitleAsync(Films, @"X:\Films\Marnie (2014)", CancellationToken.None);

        Assert.Equal([@"X:\Films\Marnie (2014)\Subs\English.srt", @"X:\Films\Marnie (2014)\Subs\2_Forced.srt"], Assert.Single(title.Videos).StrayFiles);
    }

    [Fact]
    public async Task Episodes_take_strays_with_their_own_code_or_subs_folder()
    {
        Video(@"X:\TV\Show\Season 01\Show - S01E01 - Pilot WEBDL-1080p.mkv", Probes.Plain());
        Video(@"X:\TV\Show\Season 01\Show - S01E02 - Two WEBDL-1080p.mkv", Probes.Plain());
        _disk.AddFile(@"X:\TV\Show\Season 01\Show.S01E01.1080p.WEB.h264-GRP.srt", 40_000);
        _disk.AddFile(@"X:\TV\Show\Season 01\Subs\Show - S01E02 - Two WEBDL-1080p\2_English.srt", 40_000);

        var title = await Scanner().ScanTitleAsync(Tv, @"X:\TV\Show", CancellationToken.None);

        Assert.Equal([@"X:\TV\Show\Season 01\Show.S01E01.1080p.WEB.h264-GRP.srt"], title.Videos[0].StrayFiles);
        Assert.Equal([@"X:\TV\Show\Season 01\Subs\Show - S01E02 - Two WEBDL-1080p\2_English.srt"], title.Videos[1].StrayFiles);
    }

    [Fact]
    public async Task A_covered_video_or_one_of_two_versions_gets_no_strays()
    {
        Video(@"X:\Films\A (2001)\A (2001) [Bluray-1080p].mkv", Probes.Plain());
        _disk.AddFile(@"X:\Films\A (2001)\A (2001) [Bluray-1080p].en.srt", 9);
        _disk.AddFile(@"X:\Films\A (2001)\A.2001.YIFY.srt", 9);
        Video(@"X:\Films\B (2002)\B (2002) [Bluray-1080p].mkv", Probes.Plain());
        Video(@"X:\Films\B (2002)\B (2002) [Bluray-2160p].mkv", Probes.Plain());
        _disk.AddFile(@"X:\Films\B (2002)\B.2002.YIFY.srt", 9);

        var a = await Scanner().ScanTitleAsync(Films, @"X:\Films\A (2001)", CancellationToken.None);
        var b = await Scanner().ScanTitleAsync(Films, @"X:\Films\B (2002)", CancellationToken.None);

        Assert.Empty(Assert.Single(a.Videos).StrayFiles);
        Assert.All(b.Videos, v => Assert.Empty(v.StrayFiles));
    }

    [Fact]
    public async Task Film_extras_are_left_out()
    {
        Video(@"X:\Films\Big Film (2020)\Big Film (2020).mkv", Probes.Plain());
        Video(@"X:\Films\Big Film (2020)\Big Film (2020)-trailer.mkv", Probes.Plain());
        Video(@"X:\Films\Big Film (2020)\Featurettes\Making of.mkv", Probes.Plain());

        var title = await Scanner().ScanTitleAsync(Films, @"X:\Films\Big Film (2020)", CancellationToken.None);

        Assert.Equal(@"X:\Films\Big Film (2020)\Big Film (2020).mkv", Assert.Single(title.Videos).Path);
    }

    [Fact]
    public async Task Japanese_audio_marks_a_show_as_anime()
    {
        Video(@"X:\TV\Mecha\Season 01\Mecha - S01E01.mkv", Probes.Plain(audio: "jpn"));
        Video(@"X:\TV\Mecha\Season 01\Mecha - S01E02.mkv", Probes.Plain(audio: "jpn"));

        var title = await Scanner().ScanTitleAsync(Tv, @"X:\TV\Mecha", CancellationToken.None);

        Assert.True(title.IsAnime);
        Assert.All(title.Videos, v => Assert.Equal(0, v.Urgency));
    }

    [Fact]
    public async Task An_anime_root_marks_every_show()
    {
        Video(@"X:\Anime\Dub Show\Season 01\Dub Show - S01E01.mkv", Probes.Plain(audio: "eng"));

        var title = await Scanner().ScanTitleAsync(Anime, @"X:\Anime\Dub Show", CancellationToken.None);

        Assert.True(title.IsAnime);
    }

    [Fact]
    public async Task Signs_only_anime_is_a_gap()
    {
        Video(@"X:\TV\Mecha\Season 01\Mecha - S01E01.mkv", Probes.Plain(Probes.Sub("ass", "eng", "Signs & Songs", forced: true), audio: "jpn"));

        var title = await Scanner().ScanTitleAsync(Tv, @"X:\TV\Mecha", CancellationToken.None);

        Assert.Equal(Verdict.SignsOnly, Assert.Single(title.Gaps).Verdict);
    }

    [Fact]
    public async Task An_ASS_sidecar_still_needs_the_probe_and_lists_the_video_last()
    {
        Video(@"X:\TV\Mecha\Season 01\Mecha - S01E01.mkv", Probes.Plain(audio: "jpn"));
        _disk.AddFile(@"X:\TV\Mecha\Season 01\Mecha - S01E01.en.ass", 40_000);

        var title = await Scanner().ScanTitleAsync(Tv, @"X:\TV\Mecha", CancellationToken.None);

        var video = Assert.Single(title.Gaps);
        Assert.Equal(Verdict.AssOnly, video.Verdict);
        Assert.Equal(5, video.Urgency);
        Assert.Single(_probe.Calls);
    }

    [Fact]
    public async Task Scans_every_root_and_sorts_gaps_most_urgent_first()
    {
        Video(@"X:\TV\Alpha\Season 01\Alpha - S01E01.mkv", Probes.Plain());
        Video(@"X:\TV\Alpha\Season 01\Alpha - S01E02.mkv", Probes.Plain());
        Video(@"X:\TV\Done\Season 01\Done - S01E01.mkv", Probes.Plain(Probes.Sub("subrip", "eng")));
        Video(@"X:\TV\Mecha\Season 01\Mecha - S01E01.mkv", Probes.Plain(audio: "jpn"));
        Video(@"X:\Films\Loose Film (2001).mkv", Probes.Plain(Probes.Sub("dvd_subtitle", "eng")));
        var seen = new List<ScanProgress>();

        var report = await Scanner().ScanAsync([Tv, Films], new SyncProgress<ScanProgress>(seen.Add), CancellationToken.None);

        Assert.Equal(4, report.Titles.Count);
        Assert.Equal(["Mecha", "Alpha", "Loose Film (2001)"], report.WithGaps.Select(t => t.Name));
        Assert.Equal(4, report.GapCount);
        Assert.Equal(1, report.CoveredCount);
        Assert.Equal(new ScanProgress(4, 4, ""), seen[^1]);
    }

    [Fact]
    public void A_tv_root_that_is_one_show_lists_itself()
    {
        _disk.AddFile(@"X:\TV\Show\Season 01\Show - S01E01.mkv", 1);

        Assert.Equal([@"X:\TV\Show"], Scanner().ListTitles(new LibraryRoot(@"X:\TV\Show", LibraryKind.Tv)));
    }

    private sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}

public class LibraryReportTests
{
    [Fact]
    public void With_replaces_a_title_by_key()
    {
        var report = new LibraryReport([Title("A", 1), Title("B", 2)]);

        var updated = report.With(Title("A", 0));

        Assert.Equal(["B"], updated.WithGaps.Select(t => t.Name));
        Assert.Equal(2, updated.Titles.Count);
    }

    private static TitleCoverage Title(string name, int gaps) => new(
        name,
        name,
        @"X:\TV\" + name,
        LibraryKind.Tv,
        false,
        Enumerable.Range(1, Math.Max(gaps, 1)).Select(i => new VideoCoverage(
            $@"X:\TV\{name}\{i}.mkv", 1, i, $"S01E{i:00}", "", gaps == 0 ? Verdict.Covered : Verdict.Missing, [], "en")).ToList());
}
