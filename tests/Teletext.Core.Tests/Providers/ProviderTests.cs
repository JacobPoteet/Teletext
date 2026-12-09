using System.IO.Compression;
using System.Net;
using System.Text;
using Teletext.Core.Identity;
using Teletext.Core.Library;
using Teletext.Core.Providers;

namespace Teletext.Core.Tests.Providers;

public class ProviderTests
{
    private static readonly OpenSubtitlesAccount Account = new("api-key", "jacob", "pw");

    internal static VideoIdentity Episode(MediaIds? ids = null) => new(
        @"X:\TV\The Bear\Season 1\The Bear - S01E01 - System WEBDL-1080p.mkv", LibraryKind.Tv, "The Bear", null, 1, 1,
        ReleaseName.Parse("The.Bear.S01E01.1080p.HULU.WEB-DL.DDP5.1.H.264-NTb"), "The.Bear.S01E01.1080p.HULU.WEB-DL.DDP5.1.H.264-NTb",
        ids ?? new MediaIds(ShowImdbId: "tt14452776"), 1_800, 23.976, "201");

    internal static VideoIdentity Film(MediaIds? ids = null) => new(
        @"X:\Films\Burning (2018)\Burning (2018) [Bluray-1080p].mp4", LibraryKind.Film, "Burning", 2018, null, null,
        ReleaseName.Parse("Burning (2018) [Bluray-1080p]"), null, ids ?? MediaIds.None, 8_880, 23.976, null);

    [Fact]
    public void OpenSubtitles_queries_sort_their_parameters_and_use_the_best_id()
    {
        Assert.Equal("/api/v1/subtitles?episode_number=1&languages=en&moviehash=0123456789abcdef&parent_imdb_id=14452776&season_number=1",
            OpenSubtitlesProvider.Query(Episode(), "0123456789abcdef"));
        Assert.Equal("/api/v1/subtitles?imdb_id=7282468&languages=en", OpenSubtitlesProvider.Query(Film(new MediaIds("tt7282468", 491584)), null));
        Assert.Equal("/api/v1/subtitles?languages=en&tmdb_id=491584", OpenSubtitlesProvider.Query(Film(new MediaIds(TmdbId: 491584)), null));
        Assert.Equal("/api/v1/subtitles?languages=en&query=burning&year=2018", OpenSubtitlesProvider.Query(Film(), null));
    }

    [Fact]
    public async Task OpenSubtitles_search_reads_each_file_and_its_signals()
    {
        var http = new FakeHttp().On("GET", OpenSubtitlesProvider.Query(Episode(), "abc"), """
            {"data":[
              {"attributes":{"language":"en","release":"The.Bear.S01E01.1080p.HULU.WEB-DL.DDP5.1.H.264-NTb","hearing_impaired":false,"fps":23.976,
                "download_count":5120,"ratings":8.5,"moviehash_match":true,"from_trusted":true,"uploader":{"name":"kitty"},
                "feature_details":{"season_number":1,"episode_number":1},"files":[{"file_id":9001,"file_name":"x.srt"}]}},
              {"attributes":{"language":"es","release":"spanish","files":[{"file_id":9002}]}}
            ]}
            """);
        var provider = new OpenSubtitlesProvider(http.Client(), Account, "Teletext v0.2.0");

        var found = await provider.SearchAsync(Episode(), "abc", CancellationToken.None);

        var c = Assert.Single(found);
        Assert.Equal(("9001", true, true, 23.976, 5120, "kitty", 1, 1), (c.Key, c.HashMatch, c.Trusted, c.FrameRate!.Value, c.Downloads, c.Uploader, c.Season!.Value, c.Episode!.Value));
        var request = Assert.Single(http.Requests);
        Assert.Equal("api-key", request.Headers.GetValues("Api-Key").Single());
        Assert.Equal("Teletext v0.2.0", request.Headers.UserAgent.ToString());
    }

    [Fact]
    public async Task OpenSubtitles_logs_in_once_then_downloads_and_reports_what_is_left()
    {
        var http = new FakeHttp()
            .On("POST", "/api/v1/login", """{"token":"tok","base_url":"api.opensubtitles.com","user":{"allowed_downloads":20}}""")
            .On("POST", "/api/v1/download", """{"link":"https://dl.example/file.srt","remaining":17,"reset_time_utc":"2026-12-10T00:00:00.000Z"}""")
            .On("GET", "/file.srt", "1\n00:00:01,000 --> 00:00:02,000\nHi.\n");
        var provider = new OpenSubtitlesProvider(http.Client(), Account, "Teletext v0.2.0");
        var candidate = new SubtitleCandidate("OpenSubtitles", "9001", "", false, null, 0, 0, false, false, false, "");

        var first = await provider.DownloadAsync(candidate, Episode(), CancellationToken.None);
        await provider.DownloadAsync(candidate, Episode(), CancellationToken.None);

        Assert.Equal(17, first.Remaining);
        Assert.Equal(new DateTime(2026, 12, 10, 0, 0, 0, DateTimeKind.Utc), first.ResetUtc);
        Assert.StartsWith("1\n", Encoding.UTF8.GetString(first.Bytes));
        Assert.Single(http.Requests, r => r.RequestUri!.AbsolutePath == "/api/v1/login");
        var download = http.Requests.First(r => r.RequestUri!.AbsolutePath == "/api/v1/download");
        Assert.Equal("Bearer tok", download.Headers.Authorization!.ToString());
        Assert.Contains("\"file_id\":9001", http.Bodies[http.Requests.IndexOf(download)]);
    }

    [Fact]
    public async Task OpenSubtitles_406_means_the_day_is_spent()
    {
        var http = new FakeHttp()
            .On("POST", "/api/v1/login", """{"token":"tok"}""")
            .On("POST", "/api/v1/download", """{"message":"You have downloaded your allowed 20 subtitles","remaining":0,"reset_time_utc":"2026-12-10T00:00:00Z"}""", HttpStatusCode.NotAcceptable);
        var provider = new OpenSubtitlesProvider(http.Client(), Account, "ua");

        var ex = await Assert.ThrowsAsync<QuotaExceededException>(() =>
            provider.DownloadAsync(new SubtitleCandidate("OpenSubtitles", "1", "", false, null, 0, 0, false, false, false, ""), Episode(), CancellationToken.None));

        Assert.Equal(new DateTime(2026, 12, 10, 0, 0, 0, DateTimeKind.Utc), ex.ResetUtc);
    }

    [Fact]
    public async Task OpenSubtitles_without_a_login_refuses_to_download()
    {
        var provider = new OpenSubtitlesProvider(new FakeHttp().Client(), new OpenSubtitlesAccount("key", "", ""), "ua");

        await Assert.ThrowsAsync<ProviderAuthException>(() =>
            provider.DownloadAsync(new SubtitleCandidate("OpenSubtitles", "1", "", false, null, 0, 0, false, false, false, ""), Episode(), CancellationToken.None));
    }

    [Fact]
    public async Task SubDL_searches_by_show_id_and_marks_season_packs()
    {
        var query = SubDlProvider.Query(Episode(), "sk");
        Assert.Equal("/api/v1/subtitles?api_key=sk&languages=EN&subs_per_page=30&type=tv&imdb_id=tt14452776&season_number=1&episode_number=1", query);
        var http = new FakeHttp().On("GET", query, """
            {"status":true,"subtitles":[
              {"release_name":"The.Bear.S01E01.1080p.HULU.WEB-DL-NTb","lang":"english","author":"a","url":"/subtitle/1-2.zip","season":1,"episode":1,"hi":false},
              {"release_name":"The.Bear.S01.COMPLETE.1080p.WEB","lang":"english","url":"/subtitle/3-4.zip","season":1,"episode":0,"full_season":true,"hi":true},
              {"release_name":"french","lang":"french","url":"/subtitle/5.zip"}
            ]}
            """);

        var found = await new SubDlProvider(http.Client(), "sk").SearchAsync(Episode(), null, CancellationToken.None);

        Assert.Equal(2, found.Count);
        Assert.Equal((1, (int?)1, false), (found[0].Season!.Value, found[0].Episode, found[0].HearingImpaired));
        Assert.Equal(((int?)null, true), (found[1].Episode, found[1].HearingImpaired));
    }

    [Fact]
    public async Task SubDL_not_found_is_an_empty_list()
    {
        var http = new FakeHttp().On("GET", SubDlProvider.Query(Film(), "sk"), """{"status":false,"error":"can't find movie or tv"}""");

        Assert.Empty(await new SubDlProvider(http.Client(), "sk").SearchAsync(Film(), null, CancellationToken.None));
    }

    [Fact]
    public void A_season_pack_yields_the_episode_s_own_file()
    {
        var zip = Zip(("The.Bear.S01E02.srt", "two"), ("The.Bear.S01E01.srt", "one"), ("The.Bear.S01E01.HI.srt", "one hi longer"), ("readme.txt", "x"));

        Assert.Equal("one", Encoding.UTF8.GetString(SubDlProvider.PickSrt(zip, Episode())));
        Assert.Equal("only", Encoding.UTF8.GetString(SubDlProvider.PickSrt(Zip(("whatever.srt", "only")), Film())));
        Assert.Throws<InvalidDataException>(() => SubDlProvider.PickSrt(Zip(("The.Bear.S01E05.srt", "5"), ("The.Bear.S01E06.srt", "6")), Episode()));
    }

    [Fact]
    public void Movie_hash_adds_the_size_to_both_ends_words()
    {
        var bytes = new byte[200_000];
        bytes[0] = 1;
        bytes[^8] = 2;

        Assert.Equal((200_000UL + 1 + 2).ToString("x16"), MovieHash.Compute(new MemoryStream(bytes)));
        Assert.Throws<ArgumentException>(() => MovieHash.Compute(new MemoryStream(new byte[100])));
    }

    private static byte[] Zip(params (string Name, string Text)[] files)
    {
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, text) in files)
            {
                using var stream = archive.CreateEntry(name).Open();
                stream.Write(Encoding.UTF8.GetBytes(text));
            }
        }

        return memory.ToArray();
    }
}

public sealed class BudgetAndQueueTests : IDisposable
{
    private static readonly DateTime Morning = new(2026, 12, 9, 9, 0, 0, DateTimeKind.Utc);
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "teletext-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Fact]
    public void Counts_its_own_downloads_until_the_provider_says()
    {
        var budget = new DownloadBudget(Path.Combine(_folder, "budget.json"), 20);
        Assert.Equal(20, budget.Remaining(Morning));

        budget.Spent(new DownloadResult([]), Morning);
        Assert.Equal(19, budget.Remaining(Morning));

        budget.Spent(new DownloadResult([], 5, Morning.Date.AddDays(1)), Morning);
        Assert.Equal(5, new DownloadBudget(Path.Combine(_folder, "budget.json"), 20).Remaining(Morning));
        Assert.Equal(Morning.Date.AddDays(1), budget.ResetsAt(Morning));
    }

    [Fact]
    public void A_spent_day_comes_back_at_the_reset()
    {
        var budget = new DownloadBudget(Path.Combine(_folder, "budget.json"), 20);

        budget.Exhausted(Morning.AddHours(3), Morning);
        Assert.Equal(0, budget.Remaining(Morning.AddHours(2)));
        Assert.Equal(20, budget.Remaining(Morning.AddHours(3)));
    }

    [Fact]
    public void Without_a_reset_time_a_new_utc_day_starts_over()
    {
        var budget = new DownloadBudget(Path.Combine(_folder, "budget.json"), 20);
        for (var i = 0; i < 20; i++)
        {
            budget.Spent(new DownloadResult([]), Morning);
        }

        Assert.Equal(0, budget.Remaining(Morning.AddHours(14)));
        Assert.Equal(20, budget.Remaining(Morning.AddDays(1)));
    }

    [Fact]
    public void The_queue_keeps_one_pick_per_video_across_restarts()
    {
        var path = Path.Combine(_folder, "queue.json");
        var queue = new FetchQueue(path);
        var candidate = new SubtitleCandidate("OpenSubtitles", "1", "r", false, null, 0, 0, false, false, false, "");

        queue.Add(new QueuedFetch(@"X:\a.mkv", "A", candidate, Morning));
        queue.Add(new QueuedFetch(@"X:\b.mkv", "B", candidate, Morning));
        queue.Add(new QueuedFetch(@"X:\A.MKV", "A", candidate with { Key = "2" }, Morning));

        var reloaded = new FetchQueue(path);
        Assert.Equal([@"X:\b.mkv", @"X:\A.MKV"], reloaded.Items.Select(i => i.VideoPath));
        Assert.Equal("2", reloaded.Items[1].Candidate.Key);

        reloaded.Remove(@"x:\b.mkv");
        Assert.Equal(1, new FetchQueue(path).Count);
    }
}
