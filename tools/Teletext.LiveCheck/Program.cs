using System.Globalization;
using Teletext.Core.Fetching;
using Teletext.Core.Identity;
using Teletext.Core.Library;
using Teletext.Core.Providers;
using Teletext.Core.Settings;
using Teletext.Core.Subtitles;

namespace Teletext.LiveCheck;

/// <summary>
/// Calls the live services with the keys saved in a Teletext data folder and prints what came back.
/// It takes file names only: it never opens a video or writes beside one. Searches are free.
/// A download happens only with <c>--download</c>, spends one from the data folder's budget, and
/// stays in memory.
/// </summary>
public static class Program
{
    private const string Usage = """
        Usage: Teletext.LiveCheck --data <folder> [--download] <video file name>...

          --data      A Teletext data folder whose Setup holds the keys, such as scratch\live.
          --download  Download the best candidate for the first name, to memory only. Costs one
                      OpenSubtitles download when that is the best candidate.
          names       File names as they sit in the library, such as
                      "Andor - S01E01 - Kassa WEBDL-2160p.mkv" or "Before Sunrise (1995) [Bluray-1080p].mkv".
                      With none given, it checks the catalogs only.
        """;

    public static async Task<int> Main(string[] args)
    {
        var data = "";
        var download = false;
        var names = new List<string>();
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--data" when i + 1 < args.Length:
                    data = args[++i];
                    break;
                case "--download":
                    download = true;
                    break;
                case "-h" or "--help":
                    Console.WriteLine(Usage);
                    return 0;
                default:
                    names.Add(args[i]);
                    break;
            }
        }

        if (data.Length == 0)
        {
            Console.WriteLine(Usage);
            return 2;
        }

        var settingsPath = Path.Combine(data, "settings.json");
        if (!File.Exists(settingsPath))
        {
            Console.WriteLine($"No settings at {settingsPath}. Run the app with --data {data}, open Setup and enter the keys first.");
            return 2;
        }

        var services = new SettingsStore(settingsPath, new DpapiSecretBox()).Load().Services;
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        using var cancel = new CancellationTokenSource(TimeSpan.FromMinutes(5));

        Console.WriteLine("== Catalogs ==");
        var catalogs = new List<ILibraryCatalog>();
        Add(catalogs, services.HasPlex, "Plex", () => new PlexCatalog(http, services.PlexUrl, services.PlexToken));
        Add(catalogs, services.HasSonarr, "Sonarr", () => new SonarrCatalog(http, services.SonarrUrl, services.SonarrApiKey));
        Add(catalogs, services.HasRadarr, "Radarr", () => new RadarrCatalog(http, services.RadarrUrl, services.RadarrApiKey));
        var index = await IdentityIndex.LoadAsync(catalogs, cancel.Token);
        foreach (var status in index.Statuses)
        {
            Console.WriteLine(status.Ok ? $"  {status.Name}: OK, {status.Files} files" : $"  {status.Name}: FAILED, {status.Error}");
        }

        Console.WriteLine("== Providers ==");
        var providers = new List<ISubtitleProvider>();
        var userAgent = "Teletext v" + (typeof(SettingsStore).Assembly.GetName().Version?.ToString(3) ?? "0.0.0");
        Add(providers, services.HasOpenSubtitles, "OpenSubtitles", () => new OpenSubtitlesProvider(
            http, new OpenSubtitlesAccount(services.OpenSubtitlesApiKey, services.OpenSubtitlesUsername, services.OpenSubtitlesPassword), userAgent));
        Add(providers, services.HasSubDl, "SubDL", () => new SubDlProvider(http, services.SubDlApiKey));

        var budget = new DownloadBudget(Path.Combine(data, "download-budget.json"), Math.Max(1, services.OpenSubtitlesDailyLimit));
        Console.WriteLine($"  OpenSubtitles downloads left today, by this folder's count: {budget.Remaining(DateTime.UtcNow)}");

        ScoredCandidate? first = null;
        VideoIdentity? firstVideo = null;
        foreach (var name in names)
        {
            var video = Identify(index, name);
            Console.WriteLine();
            Console.WriteLine($"== {name} ==");
            Console.WriteLine($"  {video.Kind} \"{video.Title}\" {video.Year} S{video.Season} E{video.Episode} | release {video.ReleaseText} | scene {video.SceneName ?? "-"}");
            Console.WriteLine($"  ids: imdb {video.Ids.ImdbId ?? "-"} tmdb {video.Ids.TmdbId} tvdb {video.Ids.TvdbId} | show imdb {video.Ids.ShowImdbId ?? "-"} tmdb {video.Ids.ShowTmdbId} | plex {video.PlexRatingKey ?? "-"}");
            var scored = new List<ScoredCandidate>();
            foreach (var provider in providers)
            {
                try
                {
                    var found = await provider.SearchAsync(video, null, cancel.Token);
                    var ranked = found.Select(c => Scoring.Score(video, c)).OfType<ScoredCandidate>().ToList();
                    Console.WriteLine($"  {provider.Name}: {found.Count} found, {ranked.Count} for this video");
                    scored.AddRange(ranked);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Console.WriteLine($"  {provider.Name}: FAILED, {ex.GetType().Name}: {ex.Message}");
                }
            }

            foreach (var s in scored.OrderByDescending(s => s.Score).Take(8))
            {
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"    {s.Score,3} {s.Candidate.Provider,-13} {s.Candidate.ReleaseName} [{string.Join(", ", s.Reasons)}] fps={s.Candidate.FrameRate} dl={s.Candidate.Downloads} hi={s.Candidate.HearingImpaired}"));
            }

            if (first is null && scored.Count > 0)
            {
                first = scored.OrderByDescending(s => s.Score).First();
                firstVideo = video;
            }
        }

        if (download)
        {
            Console.WriteLine();
            await DownloadAsync(providers, budget, first, firstVideo, cancel.Token);
        }

        return 0;
    }

    private static void Add<T>(List<T> list, bool isSet, string name, Func<T> make)
    {
        if (isSet)
        {
            list.Add(make());
        }
        else
        {
            Console.WriteLine($"  {name}: not set up");
        }
    }

    /// <summary>What the deck would know about this file, from its name and the catalogs alone.</summary>
    private static VideoIdentity Identify(IdentityIndex index, string fileName)
    {
        var episode = EpisodeName.Parse(fileName);
        var isTv = episode.Season is not null && episode.Episode is not null;
        var show = isTv ? fileName.Split(" - ")[0].Trim() : FilmName.Parse(fileName).TitleWithYear;
        var path = Path.Combine(@"X:\", show, fileName);
        var video = new VideoCoverage(path, episode.Season ?? 0, episode.Episode, episode.Code, episode.Title, Verdict.Missing, [], "en");
        var title = new TitleCoverage(show, show, Path.GetDirectoryName(path)!, isTv ? LibraryKind.Tv : LibraryKind.Film, false, [video]);
        return index.Resolve(title, video);
    }

    private static async Task DownloadAsync(List<ISubtitleProvider> providers, DownloadBudget budget, ScoredCandidate? pick, VideoIdentity? video, CancellationToken cancellationToken)
    {
        if (pick is null || video is null)
        {
            Console.WriteLine("== Download: nothing to download ==");
            return;
        }

        var provider = providers.First(p => p.Name == pick.Candidate.Provider);
        if (provider.CountsDownloads && budget.Remaining(DateTime.UtcNow) <= 0)
        {
            Console.WriteLine("== Download: none left today by this folder's count. Not spent ==");
            return;
        }

        Console.WriteLine($"== Download: {pick.Candidate.Provider} {pick.Candidate.ReleaseName} ==");
        try
        {
            var result = await provider.DownloadAsync(pick.Candidate, video, cancellationToken);
            if (provider.CountsDownloads)
            {
                budget.Spent(result, DateTime.UtcNow);
            }

            var cues = SrtFile.Parse(SrtFile.Decode(SrtFile.Clean(result.Bytes)));
            Console.WriteLine($"  {result.Bytes.Length} bytes, {cues.Count} cues after cleaning, last cue at {SrtFile.LastCueEnd(cues)}, English: {SrtFile.LooksEnglish(cues)}");
            Console.WriteLine($"  provider says remaining {result.Remaining?.ToString(CultureInfo.InvariantCulture) ?? "-"}, resets {result.ResetUtc?.ToString("u", CultureInfo.InvariantCulture) ?? "-"}");
            foreach (var cue in cues.Take(3))
            {
                Console.WriteLine($"    {cue.Start} {cue.Text.ReplaceLineEndings(" / ")}");
            }
        }
        catch (QuotaExceededException ex)
        {
            Console.WriteLine($"  Quota spent: {ex.Message}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Console.WriteLine($"  FAILED, {ex.GetType().Name}: {ex.Message}");
        }
    }
}
