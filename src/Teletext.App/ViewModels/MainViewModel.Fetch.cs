using System.Globalization;
using System.Net.Http;
using Teletext.App.Mvvm;
using Teletext.Core.Fetching;
using Teletext.Core.Identity;
using Teletext.Core.Library;
using Teletext.Core.Providers;
using Teletext.Core.Settings;
using Teletext.Core.Writing;
using Teletext.Theme.Controls;

namespace Teletext.App.ViewModels;

/// <summary>
/// The fetch half of the deck: pick a gap on the page, see what each provider offers for that
/// rip, and write the best one beside the video. Undo reverses Teletext's newest change.
/// </summary>
public sealed partial class MainViewModel
{
    private const int QueueCheckTicks = 120;

    private IdentityIndex _index = IdentityIndex.Empty;
    private IFetchService? _fetcher;
    private IReadOnlyList<ProviderStatus> _providerStatuses = [];
    private GapRowViewModel? _selectedGap;
    private SearchPageViewModel? _searchPage;
    private CandidateRowViewModel? _selectedCandidate;
    private bool _isWorking;
    private int _ticks;
    private CancellationTokenSource? _searching;
    private ServiceSettings _servicesAtOpen = new();

    public RelayCommand SearchCommand { get; private set; } = null!;

    public RelayCommand FetchCommand { get; private set; } = null!;

    public RelayCommand RenameStrayCommand { get; private set; } = null!;

    public RelayCommand UndoCommand { get; private set; } = null!;

    public RelayCommand BackCommand { get; private set; } = null!;

    /// <summary>Fills the page's gaps without asking, as far as <see cref="SeasonBatch"/> safely can.</summary>
    public RelayCommand BatchCommand { get; private set; } = null!;

    /// <summary>Marks the video on the search page as wanting no subtitles.</summary>
    public RelayCommand SkipCommand { get; private set; } = null!;

    /// <summary>Brings back every skipped video of the title on the page.</summary>
    public RelayCommand UnskipCommand { get; private set; } = null!;

    // ---------- Search page ----------

    /// <summary>The gap picked on the page. Picking one opens its search page and searches at once, since searches are free.</summary>
    public GapRowViewModel? SelectedGap
    {
        get => _selectedGap;
        set
        {
            if (Set(ref _selectedGap, value) && value is not null && Page is { } page)
            {
                _ = OpenSearchAsync(page.Title, value);
            }
        }
    }

    public SearchPageViewModel? SearchPage
    {
        get => _searchPage;
        private set
        {
            if (Set(ref _searchPage, value))
            {
                Raise(nameof(HasSearchPage), nameof(PageNumber), nameof(ShowTitlePage));
                RefreshFetchCommands();
            }
        }
    }

    public bool HasSearchPage => SearchPage is not null;

    /// <summary>P888 for the title page, P889 for the search page, as a set's remote would page through.</summary>
    public string PageNumber => HasSearchPage ? "P889  TELETEXT  889" : "P888  TELETEXT  888";

    public CandidateRowViewModel? SelectedCandidate
    {
        get => _selectedCandidate;
        set
        {
            if (Set(ref _selectedCandidate, value))
            {
                Raise(nameof(MatchDigits));
                RefreshFetchCommands();
            }
        }
    }

    /// <summary>The chosen candidate's score on three digits.</summary>
    public string MatchDigits => SelectedCandidate is { } c ? c.ScoreText : "---";

    public bool IsWorking
    {
        get => _isWorking;
        private set
        {
            if (Set(ref _isWorking, value))
            {
                RefreshFetchCommands();
                Raise(nameof(StatusWord), nameof(StatusLamp), nameof(StatusBlink));
            }
        }
    }

    // ---------- Readouts ----------

    /// <summary>OpenSubtitles downloads left today, or dashes without an account.</summary>
    public string DownloadsDigits => _fetcher?.DownloadsLeft is { } left ? Digits(left, 4) : "  --";

    public string QueueDigits => Digits(_fetcher?.QueueCount ?? 0, 3);

    public string UndoText => _fetcher?.LastEntry is { } e
        ? $"Undo: {(e.Action == LedgerAction.Renamed ? "rename back" : "delete")} {Path.GetFileName(e.Path)}"
        : "Nothing to undo";

    /// <summary>One lamp per service: the providers, then the catalogs.</summary>
    public IReadOnlyList<ServiceLampViewModel> ServiceLamps
    {
        get
        {
            var s = _settings.Services;
            return
            [
                ProviderLamp("OPENSUBS", OpenSubtitlesProvider.ProviderName, s.HasOpenSubtitles),
                ProviderLamp("SUBDL", SubDlProvider.ProviderName, s.HasSubDl),
                CatalogLamp("PLEX", "Plex", s.HasPlex),
                CatalogLamp("SONARR", "Sonarr", s.HasSonarr),
                CatalogLamp("RADARR", "Radarr", s.HasRadarr),
            ];
        }
    }

    // ---------- Service panel: services ----------

    private string _openSubtitlesApiKey = "";

    public string OpenSubtitlesApiKey
    {
        get => _openSubtitlesApiKey;
        set => Set(ref _openSubtitlesApiKey, value);
    }

    private string _openSubtitlesUsername = "";

    public string OpenSubtitlesUsername
    {
        get => _openSubtitlesUsername;
        set => Set(ref _openSubtitlesUsername, value);
    }

    private string _openSubtitlesPassword = "";

    public string OpenSubtitlesPassword
    {
        get => _openSubtitlesPassword;
        set => Set(ref _openSubtitlesPassword, value);
    }

    private string _openSubtitlesDailyLimit = "20";

    public string OpenSubtitlesDailyLimit
    {
        get => _openSubtitlesDailyLimit;
        set => Set(ref _openSubtitlesDailyLimit, value);
    }

    private string _subDlApiKey = "";

    public string SubDlApiKey
    {
        get => _subDlApiKey;
        set => Set(ref _subDlApiKey, value);
    }

    private string _plexUrl = "";

    public string PlexUrl
    {
        get => _plexUrl;
        set => Set(ref _plexUrl, value);
    }

    private string _plexToken = "";

    public string PlexToken
    {
        get => _plexToken;
        set => Set(ref _plexToken, value);
    }

    private string _sonarrUrl = "";

    public string SonarrUrl
    {
        get => _sonarrUrl;
        set => Set(ref _sonarrUrl, value);
    }

    private string _sonarrApiKey = "";

    public string SonarrApiKey
    {
        get => _sonarrApiKey;
        set => Set(ref _sonarrApiKey, value);
    }

    private string _radarrUrl = "";

    public string RadarrUrl
    {
        get => _radarrUrl;
        set => Set(ref _radarrUrl, value);
    }

    private string _radarrApiKey = "";

    public string RadarrApiKey
    {
        get => _radarrApiKey;
        set => Set(ref _radarrApiKey, value);
    }

    // ---------- Commands ----------

    public async Task SearchAsync()
    {
        if (SearchPage is not { } page || _fetcher is null)
        {
            return;
        }

        _searching?.Cancel();
        _searching = new CancellationTokenSource();
        var token = _searching.Token;
        page.IsSearching = true;
        page.Status = "SEARCHING...";
        page.Candidates.Clear();
        SelectedCandidate = null;
        var online = _settings.Services.HasOpenSubtitles || _settings.Services.HasSubDl;
        var noProvider = page.HasStray ? "NO PROVIDER SET UP. RENAME THE STRAY, OR ADD ONE IN SETUP." : "NO PROVIDER SET UP. ADD OPENSUBTITLES OR SUBDL IN SETUP.";
        if (!_fetcher.HasProviders)
        {
            page.IsSearching = false;
            page.Status = noProvider;
            return;
        }

        try
        {
            var result = await _fetcher.SearchAsync(page.Identity, token);
            if (token.IsCancellationRequested || SearchPage != page)
            {
                return;
            }

            _providerStatuses = result.Providers;
            foreach (var candidate in result.Candidates.Take(40))
            {
                page.Candidates.Add(new CandidateRowViewModel(candidate));
            }

            SelectedCandidate = page.Candidates.FirstOrDefault();
            page.Status = result.Candidates.Count == 0
                ? online ? "NOTHING FOUND. " + ProviderSummary(result.Providers) : noProvider
                : ProviderSummary(result.Providers);
            Raise(nameof(ServiceLamps));
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _services.Log("Search failed: " + ex);
            page.Status = "SEARCH FAILED: " + ex.Message.ToUpperInvariant();
        }
        finally
        {
            if (SearchPage == page)
            {
                page.IsSearching = false;
            }
        }
    }

    public async Task FetchAsync()
    {
        if (SearchPage is not { } page || SelectedCandidate is not { } row || _fetcher is null)
        {
            return;
        }

        await RunAsync(page, "FETCHING...", () => _fetcher.FetchAsync(page.Identity, page.Title.Key, row.Candidate, _cancel.Token));
    }

    public async Task RenameStrayAsync()
    {
        if (SearchPage is not { } page || !page.HasStray || _fetcher is null)
        {
            return;
        }

        await RunAsync(page, "CHECKING THE STRAY...", () => _fetcher.AdoptAsync(page.Identity, page.Gap.Video.StrayFiles[0], _cancel.Token));
    }

    public async Task UndoAsync()
    {
        if (_fetcher?.LastEntry is not { } entry || IsWorking)
        {
            return;
        }

        IsWorking = true;
        try
        {
            var plexKey = _index.Find(entry.VideoPath)?.PlexRatingKey;
            var result = await _fetcher.UndoAsync(entry, plexKey, _cancel.Token);
            ScanLine = result switch
            {
                UndoResult.Done => "UNDONE: " + Path.GetFileName(entry.Path).ToUpperInvariant(),
                UndoResult.Changed => "NOT UNDONE: THE FILE CHANGED SINCE TELETEXT WROTE IT",
                UndoResult.Blocked => "NOT UNDONE: SOMETHING SITS AT THE OLD NAME",
                UndoResult.Missing => "NOTHING TO UNDO: THE FILE IS GONE",
                _ => "ALREADY UNDONE",
            };
            await RescanTitleOfAsync(entry.VideoPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _services.Log("Undo failed: " + ex);
            ScanLine = "UNDO FAILED: " + ex.Message.ToUpperInvariant();
        }
        finally
        {
            IsWorking = false;
            RaiseCounters();
        }
    }

    // ---------- Internals ----------

    private void InitFetch()
    {
        SearchCommand = new RelayCommand(() => _ = SearchAsync(), () => SearchPage is not null && !IsWorking);
        FetchCommand = new RelayCommand(() => _ = FetchAsync(), () => SelectedCandidate is not null && !IsWorking);
        RenameStrayCommand = new RelayCommand(() => _ = RenameStrayAsync(), () => SearchPage is { HasStray: true } && !IsWorking);
        UndoCommand = new RelayCommand(() => _ = UndoAsync(), () => _fetcher?.LastEntry is not null && !IsWorking);
        BackCommand = new RelayCommand(CloseSearch, () => SearchPage is not null);
        SkipCommand = new RelayCommand(Skip, () => SearchPage is not null && !IsWorking);
        UnskipCommand = new RelayCommand(Unskip, () => Page is { Title.SkippedCount: > 0 } && !IsWorking);
        BatchCommand = new RelayCommand(() => _ = BatchAsync(), () => Page is { Title.GapCount: > 0 } && _fetcher is not null && !IsWorking && !IsScanning);
    }

    private void Skip()
    {
        if (SearchPage is not { } page)
        {
            return;
        }

        _skips.Add(page.Gap.Video.Path);
        CloseSearch();
        ShowSkipsChanged(page.Title.Key, "SKIPPED: " + page.Heading);
    }

    private void Unskip()
    {
        if (Page is not { } page)
        {
            return;
        }

        var count = _skips.RemoveUnder(page.Title.Location);
        ShowSkipsChanged(page.Title.Key, string.Create(CultureInfo.InvariantCulture, $"UNSKIPPED {count}"));
    }

    // Re-marks the report and redraws the page, keeping the same title in view.
    private void ShowSkipsChanged(string titleKey, string line)
    {
        ShowReport(_report);
        if (_report.Titles.FirstOrDefault(t => t.Key == titleKey) is { } title)
        {
            Page = new TitlePageViewModel(title);
        }

        ScanLine = line;
        RefreshFetchCommands();
    }

    public async Task BatchAsync()
    {
        if (Page is not { } page || _fetcher is null || IsWorking)
        {
            return;
        }

        CloseSearch();
        IsWorking = true;
        var title = page.Title;
        var videos = title.Gaps
            .OrderBy(v => v.Season).ThenBy(v => v.Episode ?? int.MaxValue)
            .Select(v => new BatchVideo(_index.Resolve(title, v), v.Code, v.StrayFiles))
            .ToList();
        var count = 0;
        var progress = new InlineProgress<BatchItem>(item =>
        {
            count++;
            ScanLine = string.Create(CultureInfo.InvariantCulture, $"BATCH {count}/{videos.Count}: {item.Code} {SeasonBatch.Word(item.Outcome)}");
            _services.Log($"Batch {title.Name} {item.Code}: {item.Outcome} {item.Detail}");
            RaiseCounters();
        });
        try
        {
            var items = await SeasonBatch.RunAsync(_fetcher, videos, title.Key, progress, _cancel.Token);
            ScanLine = "BATCH: " + SeasonBatch.Summary(items);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException)
        {
            _services.Log("Batch failed: " + ex);
            ScanLine = "BATCH FAILED: " + ex.Message.ToUpperInvariant();
        }
        finally
        {
            IsWorking = false;
            RaiseCounters();
        }

        if (title.Videos.FirstOrDefault() is { } first)
        {
            await RescanTitleOfAsync(first.Path);
        }
    }

    private void RefreshFetchCommands()
    {
        SearchCommand.Refresh();
        FetchCommand.Refresh();
        RenameStrayCommand.Refresh();
        UndoCommand.Refresh();
        BackCommand.Refresh();
        BatchCommand.Refresh();
        SkipCommand.Refresh();
        UnskipCommand.Refresh();
    }

    private void RaiseCounters()
    {
        Raise(nameof(DownloadsDigits), nameof(QueueDigits), nameof(UndoText), nameof(ServiceLamps));
        UndoCommand.Refresh();
        BatchCommand.Refresh();
    }

    /// <summary>Builds the fetcher for the current settings and loads the catalogs in the background.</summary>
    private void ConnectServices()
    {
        _fetcher = _services.CreateFetcher(_settings);
        _ = LoadCatalogsAsync();
        RaiseCounters();
    }

    private async Task LoadCatalogsAsync()
    {
        try
        {
            _index = await _services.LoadCatalogsAsync(_settings, _cancel.Token);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _services.Log("Catalogs failed: " + ex);
        }

        Raise(nameof(ServiceLamps));
    }

    private async Task OpenSearchAsync(TitleCoverage title, GapRowViewModel gap)
    {
        SearchPage = new SearchPageViewModel(title, gap, _index.Resolve(title, gap.Video));
        if (_fetcher?.IsQueued(gap.Video.Path) == true)
        {
            SearchPage.Status = "QUEUED FOR TOMORROW'S DOWNLOADS";
        }

        await SearchAsync();
    }

    private void CloseSearch()
    {
        _searching?.Cancel();
        SearchPage = null;
        SelectedCandidate = null;
        _selectedGap = null;
        Raise(nameof(SelectedGap));
    }

    private async Task RunAsync(SearchPageViewModel page, string working, Func<Task<FetchResult>> act)
    {
        IsWorking = true;
        page.Status = working;
        try
        {
            var result = await act();
            page.Status = Describe(result);
            ScanLine = (page.Heading + ": " + page.Status).Trim();
            if (result.Outcome == FetchOutcome.Written)
            {
                CloseSearch();
                await RescanTitleOfAsync(page.Gap.Video.Path);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException)
        {
            _services.Log("Fetch failed: " + ex);
            page.Status = "FAILED: " + ex.Message.ToUpperInvariant();
        }
        finally
        {
            IsWorking = false;
            RaiseCounters();
        }
    }

    private static string Describe(FetchResult result) => result.Outcome switch
    {
        FetchOutcome.Written => result.Entry?.Action == LedgerAction.Renamed ? "RENAMED TO THE PLEX NAME"
            : result.Message.Length > 0 ? result.Message.ToUpperInvariant() : "WRITTEN",
        FetchOutcome.Queued => result.Message.ToUpperInvariant(),
        FetchOutcome.TargetExists => "A SUBTITLE ALREADY SITS THERE. NOTHING WRITTEN",
        FetchOutcome.Rejected => "REJECTED: " + result.Message,
        _ => "FAILED: " + result.Message.ToUpperInvariant(),
    };

    /// <summary>Reads the title holding <paramref name="videoPath"/> again, so a filled gap leaves the list.</summary>
    private async Task RescanTitleOfAsync(string videoPath)
    {
        var title = _report.Titles.FirstOrDefault(t => t.Videos.Any(v => v.Path.Equals(videoPath, StringComparison.OrdinalIgnoreCase)));
        if (title is null)
        {
            return;
        }

        var root = RootFor(title);
        try
        {
            var fresh = await _services.ScanTitleAsync(_settings, root, title.Location, _cancel.Token);
            ShowReport(_report.With(fresh));
            if (Page?.Title.Key == fresh.Key)
            {
                Page = new TitlePageViewModel(fresh.WithSkips(_skips));
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _services.Log("Rescan failed: " + ex);
        }
    }

    private LibraryRoot RootFor(TitleCoverage title) =>
        _settings.Libraries.FirstOrDefault(r => title.Location.StartsWith(r.Path, StringComparison.OrdinalIgnoreCase))
        ?? new LibraryRoot(Path.GetDirectoryName(title.Location) ?? title.Location, title.Kind);

    /// <summary>Works through queued picks when downloads are back. Called after a scan and once a minute.</summary>
    private async Task DrainQueueAsync()
    {
        if (_fetcher is null || IsWorking || IsScanning || _fetcher.QueueCount == 0 || _fetcher.DownloadsLeft is not > 0)
        {
            return;
        }

        IsWorking = true;
        try
        {
            var before = _fetcher.QueueCount;
            var written = await _fetcher.DrainQueueAsync(Resolve, _cancel.Token);
            if (written > 0)
            {
                ScanLine = string.Create(CultureInfo.InvariantCulture, $"QUEUE: WROTE {written} OF {before}");
                foreach (var path in _fetcher.LastEntries(written).Select(e => e.VideoPath).ToList())
                {
                    await RescanTitleOfAsync(path);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _services.Log("Queue failed: " + ex);
        }
        finally
        {
            IsWorking = false;
            RaiseCounters();
        }
    }

    private VideoIdentity? Resolve(QueuedFetch item)
    {
        var title = _report.Titles.FirstOrDefault(t => t.Key == item.TitleKey);
        var video = title?.Videos.FirstOrDefault(v => v.Path.Equals(item.VideoPath, StringComparison.OrdinalIgnoreCase));
        return title is not null && video is { IsGap: true } ? _index.Resolve(title, video) : null;
    }

    private void TickFetch()
    {
        if (++_ticks % QueueCheckTicks == 0)
        {
            _ = DrainQueueAsync();
        }
    }

    private void LoadServiceFields()
    {
        var s = _settings.Services;
        _servicesAtOpen = s;
        OpenSubtitlesApiKey = s.OpenSubtitlesApiKey;
        OpenSubtitlesUsername = s.OpenSubtitlesUsername;
        OpenSubtitlesPassword = s.OpenSubtitlesPassword;
        OpenSubtitlesDailyLimit = s.OpenSubtitlesDailyLimit.ToString(CultureInfo.InvariantCulture);
        SubDlApiKey = s.SubDlApiKey;
        PlexUrl = s.PlexUrl;
        PlexToken = s.PlexToken;
        SonarrUrl = s.SonarrUrl;
        SonarrApiKey = s.SonarrApiKey;
        RadarrUrl = s.RadarrUrl;
        RadarrApiKey = s.RadarrApiKey;
        Raise(
            nameof(OpenSubtitlesApiKey), nameof(OpenSubtitlesUsername), nameof(OpenSubtitlesPassword), nameof(OpenSubtitlesDailyLimit),
            nameof(SubDlApiKey), nameof(PlexUrl), nameof(PlexToken), nameof(SonarrUrl), nameof(SonarrApiKey), nameof(RadarrUrl), nameof(RadarrApiKey));
    }

    /// <summary>True when the service fields differ from what Setup opened with; the new values go into settings.</summary>
    private bool TakeServiceFields()
    {
        var limit = int.TryParse(OpenSubtitlesDailyLimit, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : 20;
        var services = new ServiceSettings
        {
            OpenSubtitlesApiKey = OpenSubtitlesApiKey.Trim(),
            OpenSubtitlesUsername = OpenSubtitlesUsername.Trim(),
            OpenSubtitlesPassword = OpenSubtitlesPassword,
            OpenSubtitlesDailyLimit = limit,
            SubDlApiKey = SubDlApiKey.Trim(),
            PlexUrl = PlexUrl.Trim().TrimEnd('/'),
            PlexToken = PlexToken.Trim(),
            SonarrUrl = SonarrUrl.Trim().TrimEnd('/'),
            SonarrApiKey = SonarrApiKey.Trim(),
            RadarrUrl = RadarrUrl.Trim().TrimEnd('/'),
            RadarrApiKey = RadarrApiKey.Trim(),
        };
        if (services == _servicesAtOpen)
        {
            return false;
        }

        _settings = _settings with { Services = services };
        return true;
    }

    private ServiceLampViewModel ProviderLamp(string word, string name, bool isSet)
    {
        if (!isSet)
        {
            return new ServiceLampViewModel(word, LampState.Off, false, name + " is not set up");
        }

        var status = _providerStatuses.FirstOrDefault(p => p.Name == name);
        return status is { Ok: false }
            ? new ServiceLampViewModel(word, LampState.Active, true, $"{name}: {status.Error}")
            : new ServiceLampViewModel(word, LampState.Ok, false, status is null ? $"{name} is set up" : $"{name} found {status.Found} on the last search");
    }

    private ServiceLampViewModel CatalogLamp(string word, string name, bool isSet)
    {
        if (!isSet)
        {
            return new ServiceLampViewModel(word, LampState.Off, false, name + " is not set up");
        }

        var status = _index.Statuses.FirstOrDefault(s => s.Name == name);
        return status switch
        {
            null => new ServiceLampViewModel(word, LampState.Active, false, $"Reading {name}..."),
            { Ok: false } => new ServiceLampViewModel(word, LampState.Active, true, $"{name}: {status.Error}"),
            _ => new ServiceLampViewModel(word, LampState.Ok, false, $"{name} knows {status.Files} files"),
        };
    }

    private static string ProviderSummary(IReadOnlyList<ProviderStatus> providers) =>
        string.Join(" · ", providers.Where(p => p.Name != EmbeddedAssSource.ProviderName || p.Found > 0).Select(p => p.Ok
            ? string.Create(CultureInfo.InvariantCulture, $"{Short(p.Name)} {p.Found}")
            : Short(p.Name) + " FAILED"));

    private static string Short(string provider) => provider switch
    {
        OpenSubtitlesProvider.ProviderName => "OPENSUBS",
        EmbeddedAssSource.ProviderName => "IN FILE",
        _ => provider.ToUpperInvariant(),
    };
}
