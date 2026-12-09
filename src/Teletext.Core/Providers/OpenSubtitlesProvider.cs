using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Teletext.Core.Identity;

namespace Teletext.Core.Providers;

/// <summary>Jacob's OpenSubtitles.com account and the app's API consumer key.</summary>
public sealed record OpenSubtitlesAccount(string ApiKey, string Username, string Password);

/// <summary>
/// The OpenSubtitles.com REST API. Search is free; each download spends one of the account's
/// daily allowance (20 on a free account). The API key goes in a header and the login token in
/// another, never in a URL.
/// </summary>
public sealed class OpenSubtitlesProvider(HttpClient http, OpenSubtitlesAccount account, string userAgent) : ISubtitleProvider
{
    public const string ProviderName = "OpenSubtitles";
    private const string DefaultHost = "https://api.opensubtitles.com";

    private string _host = DefaultHost;
    private string? _token;

    public string Name => ProviderName;

    public bool CountsDownloads => true;

    /// <summary>Builds the search query. Parameters sorted by name, as the API asks, to save a redirect.</summary>
    public static string Query(VideoIdentity video, string? movieHash)
    {
        var p = new SortedDictionary<string, string>(StringComparer.Ordinal) { ["languages"] = "en" };
        if (movieHash is not null)
        {
            p["moviehash"] = movieHash;
        }

        if (video.IsEpisode)
        {
            if (Digits(video.Ids.ShowImdbId) is { } showImdb)
            {
                p["parent_imdb_id"] = showImdb;
            }
            else if (video.Ids.ShowTmdbId is { } showTmdb)
            {
                p["parent_tmdb_id"] = Inv(showTmdb);
            }
            else
            {
                p["query"] = video.Title.ToLowerInvariant();
            }

            if (video.Season is { } season)
            {
                p["season_number"] = Inv(season);
            }

            if (video.Episode is { } episode)
            {
                p["episode_number"] = Inv(episode);
            }
        }
        else if (Digits(video.Ids.ImdbId) is { } imdb)
        {
            p["imdb_id"] = imdb;
        }
        else if (video.Ids.TmdbId is { } tmdb)
        {
            p["tmdb_id"] = Inv(tmdb);
        }
        else
        {
            p["query"] = video.Title.ToLowerInvariant();
            if (video.Year is { } year)
            {
                p["year"] = Inv(year);
            }
        }

        return "/api/v1/subtitles?" + string.Join("&", p.Select(kv => kv.Key + "=" + Uri.EscapeDataString(kv.Value)));
    }

    public async Task<IReadOnlyList<SubtitleCandidate>> SearchAsync(VideoIdentity video, string? movieHash, CancellationToken cancellationToken)
    {
        using var request = Request(HttpMethod.Get, Query(video, movieHash));
        using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        await ThrowOnAuth(response).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var doc = await Read(response, cancellationToken).ConfigureAwait(false);
        var list = new List<SubtitleCandidate>();
        foreach (var item in doc.RootElement.Array("data"))
        {
            if (!item.TryGetProperty("attributes", out var a) || !Language(a))
            {
                continue;
            }

            var feature = a.TryGetProperty("feature_details", out var f) ? f : default;
            foreach (var file in a.Array("files"))
            {
                if (file.TryGetProperty("file_id", out var id) && id.TryGetInt64(out var fileId))
                {
                    list.Add(new SubtitleCandidate(
                        Name,
                        fileId.ToString(CultureInfo.InvariantCulture),
                        a.Str("release") ?? file.Str("file_name") ?? "",
                        Bool(a, "hearing_impaired"),
                        Number(a, "fps") is { } fps && fps > 0 ? fps : null,
                        (int)(Number(a, "download_count") ?? 0),
                        Number(a, "ratings") ?? 0,
                        Bool(a, "moviehash_match"),
                        Bool(a, "from_trusted"),
                        Bool(a, "machine_translated") || Bool(a, "ai_translated"),
                        a.TryGetProperty("uploader", out var u) ? u.Str("name") ?? "" : "",
                        feature.Int("season_number"),
                        feature.Int("episode_number")));
                }
            }
        }

        return list;
    }

    public async Task<DownloadResult> DownloadAsync(SubtitleCandidate candidate, VideoIdentity video, CancellationToken cancellationToken)
    {
        await EnsureLoginAsync(cancellationToken).ConfigureAwait(false);
        var fileId = long.Parse(candidate.Key, CultureInfo.InvariantCulture);
        using var request = Request(HttpMethod.Post, "/api/v1/download", authorized: true);
        request.Content = JsonContent.Create(new { file_id = fileId, sub_format = "srt" });
        using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        await ThrowOnAuth(response).ConfigureAwait(false);
        using var doc = await Read(response, cancellationToken).ConfigureAwait(false);
        var root = doc.RootElement;
        var reset = root.Str("reset_time_utc") is { } r && DateTime.TryParse(r, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t) ? t : (DateTime?)null;
        var remaining = root.TryGetProperty("remaining", out var rem) && rem.TryGetInt32(out var n) ? n : (int?)null;

        // 406 is how the API says the allowance is spent.
        if (response.StatusCode == HttpStatusCode.NotAcceptable)
        {
            throw new QuotaExceededException(Name, reset);
        }

        response.EnsureSuccessStatusCode();
        if (root.Str("link") is not { } link)
        {
            throw remaining is <= 0 ? new QuotaExceededException(Name, reset) : new HttpRequestException($"{Name}: the download answer had no link");
        }

        var bytes = await http.GetByteArrayAsync(link, cancellationToken).ConfigureAwait(false);
        return new DownloadResult(bytes, remaining, reset);
    }

    private async Task EnsureLoginAsync(CancellationToken cancellationToken)
    {
        if (_token is not null)
        {
            return;
        }

        if (account.Username.Length == 0 || account.Password.Length == 0)
        {
            throw new ProviderAuthException(Name, "add the account's user name and password in Setup to download");
        }

        using var request = Request(HttpMethod.Post, "/api/v1/login");
        request.Content = JsonContent.Create(new { username = account.Username, password = account.Password });
        using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        await ThrowOnAuth(response).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var doc = await Read(response, cancellationToken).ConfigureAwait(false);
        _token = doc.RootElement.Str("token") ?? throw new ProviderAuthException(Name, "login gave no token");

        // VIP accounts are sent to their own host.
        if (doc.RootElement.Str("base_url") is { } host)
        {
            _host = host.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? host.TrimEnd('/') : "https://" + host.TrimEnd('/');
        }
    }

    private HttpRequestMessage Request(HttpMethod method, string path, bool authorized = false)
    {
        var request = new HttpRequestMessage(method, _host + path);
        request.Headers.Add("Api-Key", account.ApiKey);
        request.Headers.TryAddWithoutValidation("User-Agent", userAgent);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (authorized && _token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        }

        return request;
    }

    private async Task ThrowOnAuth(HttpResponseMessage response)
    {
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            _token = null;
            var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            throw new ProviderAuthException(Name, body.Length > 200 ? body[..200] : body);
        }
    }

    private static async Task<JsonDocument> Read(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return JsonDocument.Parse(text.Length == 0 ? "{}" : text);
    }

    private static bool Language(JsonElement a) => (a.Str("language") ?? "en").StartsWith("en", StringComparison.OrdinalIgnoreCase);

    private static bool Bool(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static double? Number(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) ? d : null;

    private static string? Digits(string? imdb) => imdb is { Length: > 2 } && imdb.StartsWith("tt", StringComparison.OrdinalIgnoreCase)
        ? imdb[2..].TrimStart('0') is { Length: > 0 } d ? d : null
        : null;

    private static string Inv(int value) => value.ToString(CultureInfo.InvariantCulture);
}
