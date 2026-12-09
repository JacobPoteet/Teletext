using System.Text.Json;
using System.Text.Json.Serialization;
using Teletext.Core.Library;

namespace Teletext.Core.Settings;

/// <summary>What Teletext keeps between runs. Library paths are local data and never enter the repo.</summary>
public sealed record TeletextSettings
{
    public IReadOnlyList<LibraryRoot> Libraries { get; init; } = [];

    /// <summary>A full path, or a bare name looked up on PATH and in winget's links folder.</summary>
    public string FfprobePath { get; init; } = "ffprobe";

    /// <summary>For ASS to SRT. A full path or a bare name; next to ffprobe when not found.</summary>
    public string FfmpegPath { get; init; } = "ffmpeg";

    /// <summary>Optional timing check, from github.com/kaegi/alass. Teletext runs without it.</summary>
    public string AlassPath { get; init; } = "alass-cli";

    /// <summary>The theme's phosphor: Amber, Green or Ice.</summary>
    public string Phosphor { get; init; } = "Amber";

    /// <summary>The theme's chassis: Beige or Graphite.</summary>
    public string Chassis { get; init; } = "Beige";

    public ScanOptions ScanOptions => new();

    /// <summary>Provider accounts and the library managers Teletext reads. Secrets are plain here and sealed on disk.</summary>
    public ServiceSettings Services { get; init; } = new();
}

/// <summary>
/// Where Teletext finds subtitles and ids. Every field is optional: with none set, Teletext still
/// scans and renames strays. URLs and keys are local data and never enter the repo.
/// </summary>
public sealed record ServiceSettings
{
    /// <summary>The API consumer key from opensubtitles.com. Sealed on disk.</summary>
    public string OpenSubtitlesApiKey { get; init; } = "";

    public string OpenSubtitlesUsername { get; init; } = "";

    /// <summary>Sealed on disk.</summary>
    public string OpenSubtitlesPassword { get; init; } = "";

    /// <summary>20 on a free account, 1,000 on VIP.</summary>
    public int OpenSubtitlesDailyLimit { get; init; } = 20;

    /// <summary>Sealed on disk.</summary>
    public string SubDlApiKey { get; init; } = "";

    /// <summary>Such as <c>http://plex.local:32400</c>.</summary>
    public string PlexUrl { get; init; } = "";

    /// <summary>Sealed on disk.</summary>
    public string PlexToken { get; init; } = "";

    public string SonarrUrl { get; init; } = "";

    /// <summary>Sealed on disk.</summary>
    public string SonarrApiKey { get; init; } = "";

    public string RadarrUrl { get; init; } = "";

    /// <summary>Sealed on disk.</summary>
    public string RadarrApiKey { get; init; } = "";

    public bool HasOpenSubtitles => OpenSubtitlesApiKey.Length > 0;

    public bool HasSubDl => SubDlApiKey.Length > 0;

    public bool HasPlex => PlexUrl.Length > 0 && PlexToken.Length > 0;

    public bool HasSonarr => SonarrUrl.Length > 0 && SonarrApiKey.Length > 0;

    public bool HasRadarr => RadarrUrl.Length > 0 && RadarrApiKey.Length > 0;

    /// <summary>The same settings with each secret passed through <paramref name="map"/>.</summary>
    public ServiceSettings MapSecrets(Func<string, string> map) => this with
    {
        OpenSubtitlesApiKey = map(OpenSubtitlesApiKey),
        OpenSubtitlesPassword = map(OpenSubtitlesPassword),
        SubDlApiKey = map(SubDlApiKey),
        PlexToken = map(PlexToken),
        SonarrApiKey = map(SonarrApiKey),
        RadarrApiKey = map(RadarrApiKey),
    };
}

/// <summary>Seals secrets for the settings file. The app uses Windows DPAPI, tied to Jacob's account.</summary>
public interface ISecretBox
{
    string Seal(string plain);

    /// <summary>The plain text, or empty when the sealed text cannot be opened on this account.</summary>
    string Open(string sealedText);
}

/// <summary>Reads and writes <c>settings.json</c> in the data folder.</summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly ISecretBox? _secrets;

    /// <param name="secrets">Seals the service secrets on disk. Null keeps them plain, for tests only.</param>
    public SettingsStore(string path, ISecretBox? secrets = null)
    {
        FilePath = path;
        _secrets = secrets;
    }

    public string FilePath { get; }

    /// <summary>The saved settings, or the defaults when the file is missing or unreadable.</summary>
    public TeletextSettings Load()
    {
        try
        {
            var settings = File.Exists(FilePath)
                ? JsonSerializer.Deserialize<TeletextSettings>(File.ReadAllText(FilePath), Options) ?? new TeletextSettings()
                : new TeletextSettings();
            return _secrets is null ? settings : settings with { Services = settings.Services.MapSecrets(s => s.Length == 0 ? "" : _secrets.Open(s)) };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return new TeletextSettings();
        }
    }

    /// <summary>Writes to a temp file and renames it over the old one.</summary>
    public void Save(TeletextSettings settings)
    {
        var directory = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var temp = FilePath + ".tmp";
        var stored = _secrets is null ? settings : settings with { Services = settings.Services.MapSecrets(s => s.Length == 0 ? "" : _secrets.Seal(s)) };
        File.WriteAllText(temp, JsonSerializer.Serialize(stored, Options));
        File.Move(temp, FilePath, overwrite: true);
    }
}
