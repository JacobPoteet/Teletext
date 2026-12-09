using System.Diagnostics;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;
using Teletext.Core.Diagnostics;
using Teletext.Core.Fetching;
using Teletext.Core.Identity;
using Teletext.Core.Library;
using Teletext.Core.Media;
using Teletext.Core.Processes;
using Teletext.Core.Providers;
using Teletext.Core.Settings;
using Teletext.Core.Writing;

namespace Teletext.App.Services;

/// <summary>
/// Where the app keeps its files: <c>%LOCALAPPDATA%\Teletext</c> unless <c>--data</c> names
/// another folder. Library paths live only in these files, never in the repo.
/// </summary>
public sealed class AppPaths(string dataFolder)
{
    public static string DefaultDataFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Teletext");

    public string DataFolder { get; } = dataFolder;

    public string Settings => Path.Combine(DataFolder, "settings.json");

    /// <summary>Versioned, so a change to what a probe keeps can start a fresh cache.</summary>
    public string ProbeCache => Path.Combine(DataFolder, "probe-cache-v2.json");

    /// <summary>Every subtitle Teletext wrote or renamed, for Undo.</summary>
    public string Ledger => Path.Combine(DataFolder, "ledger.json");

    public string Budget => Path.Combine(DataFolder, "download-budget.json");

    public string Queue => Path.Combine(DataFolder, "fetch-queue.json");

    /// <summary>What each scan did and why anything went wrong.</summary>
    public string Log => Path.Combine(DataFolder, "teletext.log");
}

/// <summary>Everything the deck asks of the world, so tests can drive the view model against fakes.</summary>
public interface IDeckServices
{
    TeletextSettings LoadSettings();

    void SaveSettings(TeletextSettings settings);

    /// <summary>The full path of ffprobe, or null when it is nowhere to be found.</summary>
    string? FindFfprobe(TeletextSettings settings);

    Task<LibraryReport> ScanAsync(TeletextSettings settings, IProgress<ScanProgress>? progress, CancellationToken cancellationToken);

    Task<TitleCoverage> ScanTitleAsync(TeletextSettings settings, LibraryRoot root, string location, CancellationToken cancellationToken);

    /// <summary>Asks for a folder. Null when the user cancels.</summary>
    string? PickFolder(string title);

    void OpenFolder(string path);

    void Log(string line);

    /// <summary>Reads Plex, Sonarr and Radarr, whichever are set up. Never throws for one that is down.</summary>
    Task<IdentityIndex> LoadCatalogsAsync(TeletextSettings settings, CancellationToken cancellationToken);

    /// <summary>The fetcher for the providers in <paramref name="settings"/>.</summary>
    IFetchService CreateFetcher(TeletextSettings settings);
}

/// <summary>Windows DPAPI for the current user: only Jacob's account on this PC can open the secrets.</summary>
public sealed class DpapiSecretBox : ISecretBox
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Teletext settings");

    public string Seal(string plain) =>
        Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), Entropy, DataProtectionScope.CurrentUser));

    public string Open(string sealedText)
    {
        try
        {
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(sealedText), Entropy, DataProtectionScope.CurrentUser));
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return "";
        }
    }
}

/// <summary>The real services: ffprobe on this machine, the disk, and the probe cache in the data folder.</summary>
public sealed class DeckServices : IDeckServices
{
    private readonly AppPaths _paths;
    private readonly SettingsStore _store;
    private readonly ProbeCache _cache;
    private readonly FileLog _log;
    private readonly ProcessRunner _runner = new(job: ChildProcessJob.TryCreate());
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(60) };

    public DeckServices(AppPaths paths, FileLog log)
    {
        _paths = paths;
        _store = new SettingsStore(paths.Settings, new DpapiSecretBox());
        _cache = ProbeCache.Load(paths.ProbeCache);
        _log = log;
    }

    public TeletextSettings LoadSettings() => _store.Load();

    public void SaveSettings(TeletextSettings settings) => _store.Save(settings);

    public string? FindFfprobe(TeletextSettings settings) => ToolLocator.ResolveOnThisMachine(settings.FfprobePath)
        ?? ToolLocator.ResolveOnThisMachine(settings.FfprobePath + ".exe");

    public async Task<LibraryReport> ScanAsync(TeletextSettings settings, IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        var started = Stopwatch.StartNew();
        try
        {
            var report = await Task.Run(() => Scanner(settings).ScanAsync(settings.Libraries, progress, cancellationToken), cancellationToken);
            _log.Write($"Scanned {report.Titles.Count} titles, {report.VideoCount} videos, {report.GapCount} gaps in {started.Elapsed.TotalSeconds:0}s");
            return report;
        }
        finally
        {
            SaveCache();
        }
    }

    public async Task<TitleCoverage> ScanTitleAsync(TeletextSettings settings, LibraryRoot root, string location, CancellationToken cancellationToken)
    {
        try
        {
            return await Task.Run(() => Scanner(settings).ScanTitleAsync(root, location, cancellationToken), cancellationToken);
        }
        finally
        {
            SaveCache();
        }
    }

    public string? PickFolder(string title)
    {
        var dialog = new OpenFolderDialog { Title = title };
        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    }

    public void OpenFolder(string path)
    {
        var folder = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(folder))
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
        }
    }

    public void Log(string line) => _log.Write(line);

    /// <summary>The User-Agent OpenSubtitles asks every app to send: its name and version.</summary>
    public static string UserAgent => "Teletext v" + (Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.0.0");

    public async Task<IdentityIndex> LoadCatalogsAsync(TeletextSettings settings, CancellationToken cancellationToken)
    {
        var s = settings.Services;
        var catalogs = new List<ILibraryCatalog>();
        if (s.HasPlex)
        {
            catalogs.Add(new PlexCatalog(_http, s.PlexUrl, s.PlexToken));
        }

        if (s.HasSonarr)
        {
            catalogs.Add(new SonarrCatalog(_http, s.SonarrUrl, s.SonarrApiKey));
        }

        if (s.HasRadarr)
        {
            catalogs.Add(new RadarrCatalog(_http, s.RadarrUrl, s.RadarrApiKey));
        }

        var index = await IdentityIndex.LoadAsync(catalogs, cancellationToken);
        foreach (var status in index.Statuses)
        {
            _log.Write(status.Ok ? $"{status.Name}: {status.Files} files" : $"{status.Name} failed: {status.Error}");
        }

        return index;
    }

    public IFetchService CreateFetcher(TeletextSettings settings)
    {
        var s = settings.Services;
        var providers = new List<ISubtitleProvider>();
        if (s.HasOpenSubtitles)
        {
            providers.Add(new OpenSubtitlesProvider(_http, new OpenSubtitlesAccount(s.OpenSubtitlesApiKey, s.OpenSubtitlesUsername, s.OpenSubtitlesPassword), UserAgent));
        }

        if (s.HasSubDl)
        {
            providers.Add(new SubDlProvider(_http, s.SubDlApiKey));
        }

        var files = new PhysicalSubtitleFileSystem();
        var ledger = new Ledger(_paths.Ledger, files);
        return new FetchService(
            providers,
            new DownloadBudget(_paths.Budget, Math.Max(1, s.OpenSubtitlesDailyLimit)),
            new FetchQueue(_paths.Queue),
            new SubtitleWriter(files, ledger),
            files,
            ledger,
            s.HasPlex ? new PlexCatalog(_http, s.PlexUrl, s.PlexToken) : null,
            MovieHash.TryCompute,
            _log.Write);
    }

    private LibraryScanner Scanner(TeletextSettings settings)
    {
        var probe = new FfprobeMediaProbe(_runner, () => FindFfprobe(settings) ?? settings.FfprobePath);
        return new LibraryScanner(new PhysicalLibraryDisk(), probe, _cache, settings.ScanOptions);
    }

    private void SaveCache()
    {
        try
        {
            _cache.Save(_paths.ProbeCache);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Write("Could not save the probe cache: " + ex.Message);
        }
    }
}
