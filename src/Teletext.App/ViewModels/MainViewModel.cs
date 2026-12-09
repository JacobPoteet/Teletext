using System.Collections.ObjectModel;
using System.Globalization;
using Teletext.App.Mvvm;
using Teletext.App.Services;
using Teletext.Core.Library;
using Teletext.Core.Settings;
using Teletext.Core.Subtitles;
using Teletext.Theme.Controls;

namespace Teletext.App.ViewModels;

/// <summary>
/// The deck: monitor A lists titles with subtitle gaps, monitor B shows the chosen title's page,
/// the readouts count the whole library, and the service panel holds the library roots and the
/// services. Writing beside a video happens only through the fetch half, in MainViewModel.Fetch.
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly IDeckServices _services;
    private readonly SkipList _skips;
    private readonly Action<string, string> _applyTheme;
    private readonly Func<DateTime> _now;
    private TeletextSettings _settings;
    private LibraryReport _report = LibraryReport.Empty;
    private CancellationTokenSource _cancel = new();
    private TitleFilter _filter;
    private string _search = "";
    private TitleRowViewModel? _selected;
    private TitlePageViewModel? _page;
    private bool _isScanning;
    private bool _hasScanned;
    private double _scanFraction;
    private string _scanLine = "";
    private bool _isSetupOpen;
    private bool _settingsDirty;
    private string? _ffprobe;
    private string? _alass;
    private string _clock = "";

    /// <param name="applyTheme">Switches the theme to a phosphor and a chassis by name.</param>
    public MainViewModel(IDeckServices services, Action<string, string> applyTheme, Func<DateTime>? now = null)
    {
        _services = services;
        _applyTheme = applyTheme;
        _now = now ?? (() => DateTime.Now);
        _settings = services.LoadSettings();
        _skips = services.LoadSkips();

        ScanCommand = new RelayCommand(() => _ = ScanAsync(), () => !IsScanning && HasLibrary);
        RescanTitleCommand = new RelayCommand(() => _ = RescanTitleAsync(), () => !IsScanning && Page is not null);
        OpenTitleFolderCommand = new RelayCommand(() => _services.OpenFolder(Page!.Title.Location), () => Page is not null);
        OpenSetupCommand = new RelayCommand(OpenSetup);
        CloseSetupCommand = new RelayCommand(() => _ = CloseSetupAsync());
        AddTvCommand = new RelayCommand(() => AddLibrary(LibraryKind.Tv));
        AddFilmCommand = new RelayCommand(() => AddLibrary(LibraryKind.Film));
        ClearSearchCommand = new RelayCommand(() => Search = "");
        InitFetch();
        Tick();
    }

    public RelayCommand ScanCommand { get; }

    public RelayCommand RescanTitleCommand { get; }

    public RelayCommand OpenTitleFolderCommand { get; }

    public RelayCommand OpenSetupCommand { get; }

    public RelayCommand CloseSetupCommand { get; }

    public RelayCommand AddTvCommand { get; }

    public RelayCommand AddFilmCommand { get; }

    public RelayCommand ClearSearchCommand { get; }

    public LibraryReport Report => _report;

    public ObservableCollection<TitleRowViewModel> VisibleTitles { get; } = [];

    public ObservableCollection<LibraryRowViewModel> Libraries { get; } = [];

    public bool HasLibrary => _settings.Libraries.Count > 0;

    // ---------- Monitor A ----------

    public TitleFilter Filter
    {
        get => _filter;
        set
        {
            if (Set(ref _filter, value))
            {
                Raise(nameof(IsAll), nameof(IsTv), nameof(IsFilm), nameof(IsAnime));
                RefreshList();
            }
        }
    }

    public bool IsAll
    {
        get => Filter == TitleFilter.All;
        set => SetFilter(value, TitleFilter.All);
    }

    public bool IsTv
    {
        get => Filter == TitleFilter.Tv;
        set => SetFilter(value, TitleFilter.Tv);
    }

    public bool IsFilm
    {
        get => Filter == TitleFilter.Film;
        set => SetFilter(value, TitleFilter.Film);
    }

    public bool IsAnime
    {
        get => Filter == TitleFilter.Anime;
        set => SetFilter(value, TitleFilter.Anime);
    }

    public string Search
    {
        get => _search;
        set
        {
            if (Set(ref _search, value ?? ""))
            {
                RefreshList();
            }
        }
    }

    public TitleRowViewModel? SelectedTitle
    {
        get => _selected;
        set
        {
            if (Set(ref _selected, value) && value is not null)
            {
                CloseSearch();
                Page = new TitlePageViewModel(value.Title);
            }
        }
    }

    /// <summary>The empty state, or the scan count, printed above the list.</summary>
    public string MonitorMessage
    {
        get
        {
            if (!HasLibrary)
            {
                return "NO LIBRARY";
            }

            if (IsScanning && !_hasScanned)
            {
                return "SCANNING...";
            }

            if (!_hasScanned)
            {
                return "";
            }

            if (_report.WithGaps.Count == 0)
            {
                return "NO GAPS";
            }

            // The TITLES readout already counts them all; say so here only when a filter hides some.
            return VisibleTitles.Count == 0 ? "NOTHING MATCHES"
                : VisibleTitles.Count == _report.WithGaps.Count ? ""
                : $"{VisibleTitles.Count} OF {_report.WithGaps.Count} TITLES";
        }
    }

    // ---------- Monitor B ----------

    public TitlePageViewModel? Page
    {
        get => _page;
        private set
        {
            if (Set(ref _page, value))
            {
                Raise(nameof(HasPage), nameof(PageMessage), nameof(ShowTitlePage));
                RescanTitleCommand.Refresh();
                OpenTitleFolderCommand.Refresh();
                BatchCommand?.Refresh();
                UnskipCommand?.Refresh();
            }
        }
    }

    public bool HasPage => Page is not null;

    /// <summary>The title page shows unless a gap's search page covers it.</summary>
    public bool ShowTitlePage => HasPage && !HasSearchPage;

    /// <summary>What the page says with no title on it.</summary>
    public string PageMessage
    {
        get
        {
            if (!HasLibrary)
            {
                return "ADD A LIBRARY IN SETUP";
            }

            if (_ffprobe is null)
            {
                return "FFPROBE MISSING: WINGET INSTALL GYAN.FFMPEG";
            }

            if (!_hasScanned)
            {
                return "SCANNING...";
            }

            return _report.WithGaps.Count == 0
                ? "NO GAPS"
                : "PICK A TITLE";
        }
    }

    /// <summary>The teletext header clock: <c>TUE 09 DEC 21:04:33</c>.</summary>
    public string Clock
    {
        get => _clock;
        private set => Set(ref _clock, value);
    }

    // ---------- Readouts ----------

    public bool IsScanning
    {
        get => _isScanning;
        private set
        {
            if (Set(ref _isScanning, value))
            {
                Raise(nameof(MonitorMessage), nameof(StatusWord), nameof(StatusLamp), nameof(StatusBlink));
                ScanCommand.Refresh();
                RescanTitleCommand.Refresh();
                BatchCommand?.Refresh();
            }
        }
    }

    public double ScanFraction
    {
        get => _scanFraction;
        private set => Set(ref _scanFraction, value);
    }

    public string ScanLine
    {
        get => _scanLine;
        private set => Set(ref _scanLine, value);
    }

    /// <summary>Videos that need subtitles, on four digits.</summary>
    public string GapDigits => Digits(_report.GapCount, 4);

    /// <summary>The share of videos that have English subtitles, leaving out skipped ones.</summary>
    public string CoveredDigits
    {
        get
        {
            var counted = _report.VideoCount - _report.SkippedCount;
            return counted <= 0 ? "--" : Digits((int)Math.Floor(100.0 * _report.CoveredCount / counted), 3);
        }
    }

    public string TitleDigits => Digits(_report.WithGaps.Count, 3);

    /// <summary>The kinds of gap across the library, for the plate of lamps and counts.</summary>
    public IReadOnlyList<GapKindViewModel> GapKinds =>
    [
        Kind(Verdict.Missing, "No English track"),
        Kind(Verdict.SignsOnly, "Only forced or signs and songs tracks in English"),
        Kind(Verdict.Unknown, "A subtitle track with no language tag. It may be English"),
        Kind(Verdict.ImageOnly, "English only as PGS or VobSub pictures, which Plex burns in"),
        Kind(Verdict.AssOnly, "English only as styled ASS. Teletext adds an SRT beside it and keeps the ASS"),
    ];

    /// <summary>The header lamp's word.</summary>
    public string StatusWord => !HasLibrary ? "NO LIBRARY"
        : _ffprobe is null ? "NO FFPROBE"
        : IsScanning ? "SCANNING"
        : IsWorking ? "WORKING"
        : "READY";

    public LampState StatusLamp => !HasLibrary || _ffprobe is null ? LampState.Active
        : IsScanning || IsWorking ? LampState.Active
        : LampState.Ok;

    public bool StatusBlink => IsScanning || IsWorking || !HasLibrary || _ffprobe is null;

    // ---------- Service panel ----------

    public bool IsSetupOpen
    {
        get => _isSetupOpen;
        private set => Set(ref _isSetupOpen, value);
    }

    public bool IsAmber
    {
        get => _settings.Phosphor == "Amber";
        set => SetTheme(value, phosphor: "Amber");
    }

    public bool IsGreen
    {
        get => _settings.Phosphor == "Green";
        set => SetTheme(value, phosphor: "Green");
    }

    public bool IsIce
    {
        get => _settings.Phosphor == "Ice";
        set => SetTheme(value, phosphor: "Ice");
    }

    public bool IsBeige
    {
        get => _settings.Chassis == "Beige";
        set => SetTheme(value, chassis: "Beige");
    }

    public bool IsGraphite
    {
        get => _settings.Chassis == "Graphite";
        set => SetTheme(value, chassis: "Graphite");
    }

    /// <summary>The fix when missing. Found, the lamp says so and the path sits in the tooltip.</summary>
    public string FfprobeText => _ffprobe is null ? "winget install Gyan.FFmpeg" : "";

    public string FfprobeTip => _ffprobe ?? "Not found";

    public LampState FfprobeLamp => _ffprobe is null ? LampState.Active : LampState.Ok;

    public string FfprobeWord => _ffprobe is null ? "MISSING" : "FOUND";

    /// <summary>alass is optional: without it Teletext writes subtitles with the timing they came with.</summary>
    public string AlassText => _alass is null ? "Optional · github.com/kaegi/alass" : "";

    public string AlassTip => _alass ?? "Put alass-cli.exe on PATH to check subtitle timing";

    public LampState AlassLamp => _alass is null ? LampState.Off : LampState.Ok;

    public string AlassWord => _alass is null ? "NOT FOUND" : "FOUND";

    // ---------- Lifecycle ----------

    /// <summary>Finds ffprobe, then scans, or opens setup when no library is set.</summary>
    public async Task StartAsync()
    {
        _applyTheme(_settings.Phosphor, _settings.Chassis);
        FindTools();
        ConnectServices();
        if (!HasLibrary)
        {
            OpenSetup();
            return;
        }

        await ScanAsync();
        await DrainQueueAsync();
    }

    /// <summary>Called twice a second by the window.</summary>
    public void Tick()
    {
        Clock = _now().ToString("ddd dd MMM HH:mm:ss", CultureInfo.InvariantCulture).ToUpperInvariant();
        TickFetch();
    }

    /// <summary>Stops a scan in progress, for closing the window.</summary>
    public void Shutdown() => _cancel.Cancel();

    public async Task ScanAsync()
    {
        if (IsScanning || !HasLibrary)
        {
            return;
        }

        FindTools();
        if (_ffprobe is null)
        {
            return;
        }

        IsScanning = true;
        ScanFraction = 0;
        var progress = new Progress<ScanProgress>(p =>
        {
            ScanFraction = p.Total == 0 ? 1 : (double)p.Done / p.Total;
            ScanLine = p.Current.Length == 0
                ? ""
                : string.Create(CultureInfo.InvariantCulture, $"{p.Done + 1}/{p.Total} {p.Current.ToUpperInvariant()}");
        });
        try
        {
            var report = await _services.ScanAsync(_settings, progress, _cancel.Token);
            _hasScanned = true;
            ShowReport(report);
            ScanLine = string.Create(CultureInfo.InvariantCulture,
                $"{report.VideoCount} VIDEOS · {report.Titles.Count} TITLES · {_now():HH:mm}");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _services.Log("Scan failed: " + ex);
            ScanLine = "SCAN FAILED: " + ex.Message.ToUpperInvariant();
        }
        finally
        {
            IsScanning = false;
            ScanFraction = _hasScanned ? 1 : 0;
            Raise(nameof(PageMessage), nameof(MonitorMessage));
        }
    }

    public async Task RescanTitleAsync()
    {
        if (Page is not { } page || IsScanning)
        {
            return;
        }

        var root = _settings.Libraries.FirstOrDefault(r => page.Title.Location.StartsWith(r.Path, StringComparison.OrdinalIgnoreCase))
            ?? new LibraryRoot(Path.GetDirectoryName(page.Title.Location) ?? page.Title.Location, page.Title.Kind);
        IsScanning = true;
        ScanLine = "RESCAN " + page.Title.Name.ToUpperInvariant();
        try
        {
            var title = await _services.ScanTitleAsync(_settings, root, page.Title.Location, _cancel.Token);
            ShowReport(_report.With(title));
            Page = new TitlePageViewModel(title.WithSkips(_skips));
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _services.Log("Rescan failed: " + ex);
            ScanLine = "RESCAN FAILED: " + ex.Message.ToUpperInvariant();
        }
        finally
        {
            IsScanning = false;
        }
    }

    // ---------- Internals ----------

    private void ShowReport(LibraryReport report)
    {
        _report = report.WithSkips(_skips);
        RefreshList();
        Raise(
            nameof(Report), nameof(GapKinds), nameof(GapDigits), nameof(CoveredDigits), nameof(TitleDigits),
            nameof(PageMessage));
    }

    private void RefreshList()
    {
        var keep = SelectedTitle?.Key;
        var rows = _report.WithGaps
            .Where(t => Filter switch
            {
                TitleFilter.Tv => t.Kind == LibraryKind.Tv && !t.IsAnime,
                TitleFilter.Film => t.Kind == LibraryKind.Film,
                TitleFilter.Anime => t.IsAnime,
                _ => true,
            })
            .Where(t => Search.Length == 0 || t.Name.Contains(Search.Trim(), StringComparison.OrdinalIgnoreCase))
            .Select(t => new TitleRowViewModel(t))
            .ToList();

        VisibleTitles.Clear();
        foreach (var row in rows)
        {
            VisibleTitles.Add(row);
        }

        // Keep the page on the same title when it is still listed; a title with no gaps left stays on screen.
        var again = rows.FirstOrDefault(r => r.Key == keep);
        _selected = again;
        Raise(nameof(SelectedTitle), nameof(MonitorMessage));
        if (again is not null)
        {
            Page = new TitlePageViewModel(again.Title);
        }
        else if (keep is not null && _report.Titles.FirstOrDefault(t => t.Key == keep) is { } stayed)
        {
            Page = new TitlePageViewModel(stayed);
        }
    }

    private void SetFilter(bool value, TitleFilter filter)
    {
        if (value)
        {
            Filter = filter;
        }
    }

    private void SetTheme(bool value, string? phosphor = null, string? chassis = null)
    {
        if (!value)
        {
            return;
        }

        _settings = _settings with { Phosphor = phosphor ?? _settings.Phosphor, Chassis = chassis ?? _settings.Chassis };
        _applyTheme(_settings.Phosphor, _settings.Chassis);
        _services.SaveSettings(_settings);
        Raise(nameof(IsAmber), nameof(IsGreen), nameof(IsIce), nameof(IsBeige), nameof(IsGraphite));
    }

    private void FindTools()
    {
        _ffprobe = _services.FindFfprobe(_settings);
        _alass = _services.FindAlass(_settings);
        Raise(nameof(AlassText), nameof(AlassTip), nameof(AlassLamp), nameof(AlassWord), nameof(FfprobeTip), nameof(FfprobeText), nameof(FfprobeLamp), nameof(FfprobeWord), nameof(StatusWord), nameof(StatusLamp), nameof(StatusBlink), nameof(PageMessage));
        ScanCommand.Refresh();
    }

    private void OpenSetup()
    {
        Libraries.Clear();
        foreach (var root in _settings.Libraries)
        {
            Libraries.Add(new LibraryRowViewModel(root, RemoveLibrary, MarkDirty));
        }

        _settingsDirty = false;
        LoadServiceFields();
        FindTools();
        IsSetupOpen = true;
    }

    private async Task CloseSetupAsync()
    {
        IsSetupOpen = false;
        if (TakeServiceFields())
        {
            _services.SaveSettings(_settings);
            ConnectServices();
        }

        if (!_settingsDirty)
        {
            return;
        }

        _settings = _settings with { Libraries = Libraries.Select(l => l.ToRoot()).ToList() };
        _services.SaveSettings(_settings);
        _settingsDirty = false;
        Raise(nameof(HasLibrary), nameof(MonitorMessage), nameof(PageMessage), nameof(StatusWord), nameof(StatusLamp), nameof(StatusBlink));
        ScanCommand.Refresh();
        if (!HasLibrary)
        {
            _hasScanned = false;
            Page = null;
            ShowReport(LibraryReport.Empty);
            return;
        }

        await ScanAsync();
    }

    private void AddLibrary(LibraryKind kind)
    {
        var folder = _services.PickFolder(kind == LibraryKind.Film ? "Choose a film library" : "Choose a TV library");
        if (folder is null || Libraries.Any(l => l.Path.Equals(folder, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        var anime = folder.Contains("anime", StringComparison.OrdinalIgnoreCase);
        Libraries.Add(new LibraryRowViewModel(new LibraryRoot(folder, kind, anime), RemoveLibrary, MarkDirty));
        MarkDirty();
    }

    private void RemoveLibrary(LibraryRowViewModel row)
    {
        Libraries.Remove(row);
        MarkDirty();
    }

    private void MarkDirty() => _settingsDirty = true;

    private GapKindViewModel Kind(Verdict verdict, string detail) =>
        new(Coverage.Word(verdict), Digits(_report.Count(verdict), 3), Lamp(verdict), detail);

    private LampState Lamp(Verdict verdict) => _report.Count(verdict) > 0 ? LampState.Active : LampState.Off;

    internal static string Digits(int value, int width)
    {
        var max = (int)Math.Pow(10, width) - 1;
        return Math.Min(value, max).ToString(CultureInfo.InvariantCulture).PadLeft(width);
    }
}
