using System.Net;
using Teletext.Core.Identity;
using Teletext.Core.Library;
using Teletext.Core.Subtitles;

namespace Teletext.Core.Tests.Identity;

public class CatalogTests
{
    private const string Sonarr = "http://sonarr:8989";

    [Fact]
    public async Task Sonarr_gives_each_episode_file_its_scene_name_and_the_show_ids()
    {
        var http = new FakeHttp()
            .On("GET", "/api/v3/series", """[{"id":7,"title":"The Bear","imdbId":"tt14452776","tvdbId":403245,"tmdbId":136315}]""")
            .On("GET", "/api/v3/episodefile?seriesId=7", """
                [{"id":1,"path":"/tv/The Bear/Season 1/The Bear - S01E01 - System WEBDL-1080p.mkv",
                  "sceneName":"The.Bear.S01E01.1080p.HULU.WEB-DL.DDP5.1.H.264-NTb","releaseGroup":"NTb"}]
                """);

        var files = await new SonarrCatalog(http.Client(), Sonarr + "/", "key123").LoadAsync(CancellationToken.None);

        var file = Assert.Single(files);
        Assert.Equal("The Bear - S01E01 - System WEBDL-1080p.mkv", file.FileName);
        Assert.Equal("The.Bear.S01E01.1080p.HULU.WEB-DL.DDP5.1.H.264-NTb", file.SceneName);
        Assert.Equal(new MediaIds(ShowImdbId: "tt14452776", ShowTmdbId: 136315, ShowTvdbId: 403245), file.Ids);
        Assert.All(http.Requests, r => Assert.Equal("key123", r.Headers.GetValues("X-Api-Key").Single()));
    }

    [Fact]
    public async Task Radarr_falls_back_to_the_original_file_name()
    {
        var http = new FakeHttp().On("GET", "/api/v3/movie", """
            [{"title":"Burning","imdbId":"tt7282468","tmdbId":491584,
              "movieFile":{"path":"/movies/Burning (2018)/Burning (2018) [Bluray-1080p].mp4","originalFilePath":"Burning.2018.1080p.BluRay.x264-FGT/Burning.2018.1080p.BluRay.x264-FGT.mkv"}},
             {"title":"Not downloaded","imdbId":"tt1"}]
            """);

        var file = Assert.Single(await new RadarrCatalog(http.Client(), "http://radarr", "k").LoadAsync(CancellationToken.None));

        Assert.Equal("Burning (2018) [Bluray-1080p].mp4", file.FileName);
        Assert.Equal("Burning.2018.1080p.BluRay.x264-FGT", file.SceneName);
        Assert.Equal(new MediaIds("tt7282468", 491584), file.Ids);
    }

    [Fact]
    public async Task Plex_gives_ids_and_rating_keys_and_keeps_the_token_out_of_urls()
    {
        var http = new FakeHttp()
            .On("GET", "/library/sections", """{"MediaContainer":{"Directory":[{"key":"1","type":"movie"},{"key":"2","type":"show"},{"key":"3","type":"artist"}]}}""")
            .On("GET", "/library/sections/1/all?type=1&includeGuids=1", """
                {"MediaContainer":{"Metadata":[{"ratingKey":"101","Guid":[{"id":"imdb://tt0112471"},{"id":"tmdb://76"}],
                 "Media":[{"Part":[{"file":"\\\\nas\\plex\\Movies\\Before Sunrise (1995)\\Before Sunrise (1995) [Bluray-1080p].mkv"}]}]}]}}
                """)
            .On("GET", "/library/sections/2/all?type=2&includeGuids=1", """{"MediaContainer":{"Metadata":[{"ratingKey":"200","Guid":[{"id":"tvdb://403245"},{"id":"imdb://tt14452776"}]}]}}""")
            .On("GET", "/library/sections/2/all?type=4&includeGuids=1", """
                {"MediaContainer":{"Metadata":[{"ratingKey":"201","grandparentRatingKey":"200","Guid":[{"id":"imdb://tt20000001"}],
                 "Media":[{"Part":[{"file":"/data/tv/The Bear/Season 1/The Bear - S01E01 - System WEBDL-1080p.mkv"}]}]}]}}
                """)
            .On("PUT", "/library/metadata/201/refresh", "");
        var plex = new PlexCatalog(http.Client(), "http://plex:32400", "secret-token");

        var files = await plex.LoadAsync(CancellationToken.None);
        await plex.RefreshAsync("201", CancellationToken.None);

        Assert.Equal(2, files.Count);
        Assert.Equal(new KnownFile("Before Sunrise (1995) [Bluray-1080p].mkv", null, null, new MediaIds("tt0112471", 76), "101"), files[0]);
        Assert.Equal(new MediaIds("tt20000001", ShowImdbId: "tt14452776", ShowTvdbId: 403245), files[1].Ids);
        Assert.All(http.Requests, r => Assert.DoesNotContain("secret-token", r.RequestUri!.ToString()));
        Assert.All(http.Requests, r => Assert.Equal("secret-token", r.Headers.GetValues("X-Plex-Token").Single()));
    }

    [Fact]
    public async Task The_index_merges_catalogs_and_reports_one_that_fails()
    {
        var plex = new FakeCatalog("Plex", new KnownFile("The Bear - S01E01 - System WEBDL-1080p.mkv", null, null, new MediaIds("tt20000001", ShowImdbId: "tt14452776"), "201"));
        var sonarr = new FakeCatalog("Sonarr", new KnownFile("The Bear - S01E01 - System WEBDL-1080p.mkv", "The.Bear.S01E01.1080p.HULU.WEB-DL.DDP5.1.H.264-NTb", "NTb", new MediaIds(ShowTvdbId: 403245)));
        var radarr = new FakeCatalog("Radarr", error: new HttpRequestException("connection refused"));

        var index = await IdentityIndex.LoadAsync([plex, sonarr, radarr], CancellationToken.None);

        Assert.Equal([("Plex", true), ("Sonarr", true), ("Radarr", false)], index.Statuses.Select(s => (s.Name, s.Ok)));
        var video = new VideoCoverage(@"X:\TV\The Bear\Season 1\The Bear - S01E01 - System WEBDL-1080p.mkv", 1, 1, "S01E01", "System",
            Verdict.Missing, [], "en", DurationSeconds: 1_800, FrameRate: 23.976);
        var title = new TitleCoverage("The Bear", "The Bear", @"X:\TV\The Bear", LibraryKind.Tv, false, [video]);

        var id = index.Resolve(title, video);

        Assert.Equal(("The Bear", 1, 1), (id.Title, id.Season, id.Episode));
        Assert.Equal(new MediaIds("tt20000001", ShowImdbId: "tt14452776", ShowTvdbId: 403245), id.Ids);
        Assert.Equal("201", id.PlexRatingKey);
        Assert.Equal("WEB · HULU · NTb · 1080p", id.ReleaseText);
    }

    [Fact]
    public void Without_catalogs_a_film_resolves_from_its_name_alone()
    {
        var video = new VideoCoverage(@"X:\Films\Before Sunrise (1995)\Before Sunrise (1995) [Bluray-1080p].mkv", 0, null, "1080p", "Before Sunrise (1995)", Verdict.Missing, [], "en");
        var title = new TitleCoverage("film:Before Sunrise (1995)", "Before Sunrise (1995)", @"X:\Films\Before Sunrise (1995)", LibraryKind.Film, false, [video]);

        var id = IdentityIndex.Empty.Resolve(title, video);

        Assert.Equal(("Before Sunrise", 1995, (int?)null), (id.Title, id.Year, id.Season));
        Assert.Equal("BLURAY · 1080p", id.ReleaseText);
        Assert.True(id.Ids.IsEmpty);
    }

    private sealed class FakeCatalog(string name, KnownFile? file = null, Exception? error = null) : ILibraryCatalog
    {
        public string Name => name;

        public Task<IReadOnlyList<KnownFile>> LoadAsync(CancellationToken cancellationToken) =>
            error is null ? Task.FromResult<IReadOnlyList<KnownFile>>(file is null ? [] : [file]) : Task.FromException<IReadOnlyList<KnownFile>>(error);
    }
}
