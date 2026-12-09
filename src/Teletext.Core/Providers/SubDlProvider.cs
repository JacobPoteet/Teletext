using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using Teletext.Core.Identity;
using Teletext.Core.Library;

namespace Teletext.Core.Providers;

/// <summary>
/// The SubDL API. It searches by IMDb or TMDB id, or by name, and serves each subtitle as a zip.
/// No daily download limit. Its API key travels in the query string, as SubDL requires, so
/// Teletext never logs a SubDL URL.
/// </summary>
public sealed class SubDlProvider(HttpClient http, string apiKey) : ISubtitleProvider
{
    public const string ProviderName = "SubDL";
    private const string ApiHost = "https://api.subdl.com";
    private const string DownloadHost = "https://dl.subdl.com";

    public string Name => ProviderName;

    public bool CountsDownloads => false;

    public static string Query(VideoIdentity video, string apiKey)
    {
        var p = new List<(string, string)> { ("api_key", apiKey), ("languages", "EN"), ("subs_per_page", "30") };
        p.Add(("type", video.IsEpisode ? "tv" : "movie"));
        var imdb = video.IsEpisode ? video.Ids.ShowImdbId : video.Ids.ImdbId;
        var tmdb = video.IsEpisode ? video.Ids.ShowTmdbId : video.Ids.TmdbId;
        if (imdb is not null)
        {
            p.Add(("imdb_id", imdb));
        }
        else if (tmdb is { } t)
        {
            p.Add(("tmdb_id", t.ToString(CultureInfo.InvariantCulture)));
        }
        else
        {
            p.Add(("film_name", video.Title));
            if (video.Year is { } year)
            {
                p.Add(("year", year.ToString(CultureInfo.InvariantCulture)));
            }
        }

        if (video.Season is { } season)
        {
            p.Add(("season_number", season.ToString(CultureInfo.InvariantCulture)));
        }

        if (video.Episode is { } episode)
        {
            p.Add(("episode_number", episode.ToString(CultureInfo.InvariantCulture)));
        }

        return "/api/v1/subtitles?" + string.Join("&", p.Select(kv => kv.Item1 + "=" + Uri.EscapeDataString(kv.Item2)));
    }

    public async Task<IReadOnlyList<SubtitleCandidate>> SearchAsync(VideoIdentity video, string? movieHash, CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync(ApiHost + Query(video, apiKey), cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden)
        {
            throw new ProviderAuthException(Name, "the API key was refused");
        }

        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
        var root = doc.RootElement;
        if (root.TryGetProperty("status", out var status) && status.ValueKind == JsonValueKind.False)
        {
            // SubDL answers "not found" with status false and an error message.
            return [];
        }

        var list = new List<SubtitleCandidate>();
        foreach (var sub in root.Array("subtitles"))
        {
            if (sub.Str("url") is not { } url || !(sub.Str("lang") ?? sub.Str("language") ?? "english").StartsWith("en", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // A season pack holds every episode; the download step picks the right file.
            var fullSeason = sub.TryGetProperty("full_season", out var fs) && fs.ValueKind == JsonValueKind.True;
            list.Add(new SubtitleCandidate(
                Name,
                url,
                sub.Str("release_name") ?? sub.Str("name") ?? "",
                sub.TryGetProperty("hi", out var hi) && hi.ValueKind == JsonValueKind.True,
                null,
                0,
                0,
                false,
                false,
                false,
                sub.Str("author") ?? "",
                sub.Int("season"),
                fullSeason ? null : sub.Int("episode")));
        }

        return list;
    }

    public async Task<DownloadResult> DownloadAsync(SubtitleCandidate candidate, VideoIdentity video, CancellationToken cancellationToken)
    {
        var url = candidate.Key.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? candidate.Key : DownloadHost + candidate.Key;
        var zip = await http.GetByteArrayAsync(url, cancellationToken).ConfigureAwait(false);
        return new DownloadResult(PickSrt(zip, video));
    }

    /// <summary>
    /// The SRT in an archive that serves the video: the only one, or for a season pack the one
    /// named with the episode's code. Throws when none fits, rather than guess.
    /// </summary>
    public static byte[] PickSrt(byte[] zip, VideoIdentity video)
    {
        using var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
        var srts = archive.Entries.Where(e => e.FullName.EndsWith(".srt", StringComparison.OrdinalIgnoreCase) && e.Length > 0).ToList();
        if (video.IsEpisode && srts.Count > 1 && video.Season is { } s && video.Episode is { } ep)
        {
            srts = srts.Where(e => EpisodeName.Parse(e.Name) is { Season: var es, Episode: var ee } && es == s && ee == ep).ToList();
        }

        var pick = srts.Count switch
        {
            0 => throw new InvalidDataException("The archive holds no SRT for this video"),
            1 => srts[0],
            _ => srts.OrderBy(e => e.Name.Contains("sdh", StringComparison.OrdinalIgnoreCase) || e.Name.Contains(".hi.", StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(e => e.Length)
                .First(),
        };

        using var stream = pick.Open();
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }
}
