using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Teletext.Core.Identity;

/// <summary>Database ids for a video. For an episode, the show's ids sit beside the episode's own.</summary>
public sealed record MediaIds(
    string? ImdbId = null,
    int? TmdbId = null,
    int? TvdbId = null,
    string? ShowImdbId = null,
    int? ShowTmdbId = null,
    int? ShowTvdbId = null)
{
    public static MediaIds None { get; } = new();

    public bool IsEmpty => this == None;

    /// <summary>Fills each empty id from <paramref name="other"/>.</summary>
    public MediaIds Or(MediaIds other) => new(
        ImdbId ?? other.ImdbId,
        TmdbId ?? other.TmdbId,
        TvdbId ?? other.TvdbId,
        ShowImdbId ?? other.ShowImdbId,
        ShowTmdbId ?? other.ShowTmdbId,
        ShowTvdbId ?? other.ShowTvdbId);
}

/// <summary>One video file as a library manager knows it, matched to Teletext's scan by file name.</summary>
/// <param name="SceneName">The release name the file had before it was renamed, or null.</param>
/// <param name="PlexRatingKey">Plex's key for the item, used to ask Plex to refresh it.</param>
public sealed record KnownFile(string FileName, string? SceneName, string? ReleaseGroup, MediaIds Ids, string? PlexRatingKey = null);

/// <summary>A read-only source of what a library manager knows about each file: Plex, Sonarr or Radarr.</summary>
public interface ILibraryCatalog
{
    string Name { get; }

    Task<IReadOnlyList<KnownFile>> LoadAsync(CancellationToken cancellationToken);
}

/// <summary>Asks Plex to read an item's folder again, so a new subtitle shows without a library scan.</summary>
public interface IPlexRefresher
{
    Task RefreshAsync(string ratingKey, CancellationToken cancellationToken);
}

/// <summary>Shared JSON reading for the catalogs. Their APIs add fields often, so reads are lenient.</summary>
internal static class Json
{
    public static async Task<JsonDocument> GetAsync(HttpClient http, string url, Action<HttpRequestHeaders> headers, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        headers(request.Headers);
        using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    public static string? Str(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;

    public static int? Int(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) && i > 0 ? i : null;

    public static IEnumerable<JsonElement> Array(this JsonElement e, string? name = null)
    {
        var target = e;
        if (name is not null && !(e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out target)))
        {
            return [];
        }

        return target.ValueKind == JsonValueKind.Array ? target.EnumerateArray() : [];
    }

    /// <summary>The file name from a server path in either slash style: <c>/tv/Show/S01/a.mkv</c> or <c>D:\tv\a.mkv</c>.</summary>
    public static string FileName(string path)
    {
        var cut = path.LastIndexOfAny(['/', '\\']);
        return cut >= 0 ? path[(cut + 1)..] : path;
    }

    public static string Url(string baseUrl, string path) => baseUrl.TrimEnd('/') + path;

    public static string Inv(int value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Sonarr's v3 API: each series, then each episode file's original release name.</summary>
public sealed class SonarrCatalog(HttpClient http, string baseUrl, string apiKey) : ILibraryCatalog
{
    public string Name => "Sonarr";

    public async Task<IReadOnlyList<KnownFile>> LoadAsync(CancellationToken cancellationToken)
    {
        void Key(HttpRequestHeaders h) => h.Add("X-Api-Key", apiKey);
        using var series = await Json.GetAsync(http, Json.Url(baseUrl, "/api/v3/series"), Key, cancellationToken).ConfigureAwait(false);
        var files = new List<KnownFile>();
        foreach (var show in series.RootElement.Array())
        {
            if (show.Int("id") is not { } id)
            {
                continue;
            }

            var ids = new MediaIds(ShowImdbId: show.Str("imdbId"), ShowTmdbId: show.Int("tmdbId"), ShowTvdbId: show.Int("tvdbId"));
            using var episodeFiles = await Json.GetAsync(http, Json.Url(baseUrl, "/api/v3/episodefile?seriesId=" + Json.Inv(id)), Key, cancellationToken).ConfigureAwait(false);
            foreach (var file in episodeFiles.RootElement.Array())
            {
                if ((file.Str("path") ?? file.Str("relativePath")) is { } path)
                {
                    files.Add(new KnownFile(Json.FileName(path), file.Str("sceneName"), file.Str("releaseGroup"), ids));
                }
            }
        }

        return files;
    }
}

/// <summary>Radarr's v3 API: every film with its file's original release name.</summary>
public sealed class RadarrCatalog(HttpClient http, string baseUrl, string apiKey) : ILibraryCatalog
{
    public string Name => "Radarr";

    public async Task<IReadOnlyList<KnownFile>> LoadAsync(CancellationToken cancellationToken)
    {
        using var movies = await Json.GetAsync(http, Json.Url(baseUrl, "/api/v3/movie"), h => h.Add("X-Api-Key", apiKey), cancellationToken).ConfigureAwait(false);
        var files = new List<KnownFile>();
        foreach (var movie in movies.RootElement.Array())
        {
            if (!movie.TryGetProperty("movieFile", out var file) || (file.Str("path") ?? file.Str("relativePath")) is not { } path)
            {
                continue;
            }

            var scene = file.Str("sceneName") ?? (file.Str("originalFilePath") is { } original ? Path.GetFileNameWithoutExtension(Json.FileName(original)) : null);
            files.Add(new KnownFile(Json.FileName(path), scene, file.Str("releaseGroup"), new MediaIds(movie.Str("imdbId"), movie.Int("tmdbId"))));
        }

        return files;
    }
}

/// <summary>
/// Plex's own match for every file: ids from its agents, and the rating key that a refresh needs.
/// Read-only apart from <see cref="RefreshAsync"/>. The token goes in a header, never the URL, so
/// it stays out of logs.
/// </summary>
public sealed class PlexCatalog(HttpClient http, string baseUrl, string token) : ILibraryCatalog, IPlexRefresher
{
    public string Name => "Plex";

    public async Task<IReadOnlyList<KnownFile>> LoadAsync(CancellationToken cancellationToken)
    {
        using var sections = await Get("/library/sections", cancellationToken).ConfigureAwait(false);
        var files = new List<KnownFile>();
        foreach (var section in Container(sections).Array("Directory"))
        {
            if (section.Str("key") is not { } key)
            {
                continue;
            }

            switch (section.Str("type"))
            {
                case "movie":
                    using (var movies = await Get($"/library/sections/{key}/all?type=1&includeGuids=1", cancellationToken).ConfigureAwait(false))
                    {
                        foreach (var item in Container(movies).Array("Metadata"))
                        {
                            AddParts(files, item, Ids(item));
                        }
                    }

                    break;
                case "show":
                    var shows = new Dictionary<string, MediaIds>();
                    using (var list = await Get($"/library/sections/{key}/all?type=2&includeGuids=1", cancellationToken).ConfigureAwait(false))
                    {
                        foreach (var show in Container(list).Array("Metadata"))
                        {
                            if (show.Str("ratingKey") is { } showKey)
                            {
                                var ids = Ids(show);
                                shows[showKey] = new MediaIds(ShowImdbId: ids.ImdbId, ShowTmdbId: ids.TmdbId, ShowTvdbId: ids.TvdbId);
                            }
                        }
                    }

                    using (var episodes = await Get($"/library/sections/{key}/all?type=4&includeGuids=1", cancellationToken).ConfigureAwait(false))
                    {
                        foreach (var item in Container(episodes).Array("Metadata"))
                        {
                            var show = item.Str("grandparentRatingKey") is { } g && shows.TryGetValue(g, out var s) ? s : MediaIds.None;
                            AddParts(files, item, Ids(item).Or(show));
                        }
                    }

                    break;
            }
        }

        return files;
    }

    public async Task RefreshAsync(string ratingKey, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, Json.Url(baseUrl, $"/library/metadata/{Uri.EscapeDataString(ratingKey)}/refresh"));
        request.Headers.Add("X-Plex-Token", token);
        using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
    }

    private Task<JsonDocument> Get(string path, CancellationToken cancellationToken) =>
        Json.GetAsync(http, Json.Url(baseUrl, path), h => h.Add("X-Plex-Token", token), cancellationToken);

    private static JsonElement Container(JsonDocument doc) =>
        doc.RootElement.TryGetProperty("MediaContainer", out var c) ? c : default;

    private static void AddParts(List<KnownFile> files, JsonElement item, MediaIds ids)
    {
        foreach (var media in item.Array("Media"))
        {
            foreach (var part in media.Array("Part"))
            {
                if (part.Str("file") is { } file)
                {
                    files.Add(new KnownFile(Json.FileName(file), null, null, ids, item.Str("ratingKey")));
                }
            }
        }
    }

    // Plex's new agents list ids as Guid entries: imdb://tt0111161, tmdb://278, tvdb://81189.
    private static MediaIds Ids(JsonElement item)
    {
        string? imdb = null;
        int? tmdb = null, tvdb = null;
        foreach (var guid in item.Array("Guid"))
        {
            var id = guid.Str("id") ?? "";
            if (id.StartsWith("imdb://", StringComparison.Ordinal))
            {
                imdb = id[7..];
            }
            else if (id.StartsWith("tmdb://", StringComparison.Ordinal) && int.TryParse(id[7..], CultureInfo.InvariantCulture, out var t))
            {
                tmdb = t;
            }
            else if (id.StartsWith("tvdb://", StringComparison.Ordinal) && int.TryParse(id[7..], CultureInfo.InvariantCulture, out var v))
            {
                tvdb = v;
            }
        }

        return new MediaIds(imdb, tmdb, tvdb);
    }
}
