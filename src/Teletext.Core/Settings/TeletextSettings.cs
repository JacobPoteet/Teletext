using System.Text.Json;
using System.Text.Json.Serialization;
using Teletext.Core.Library;

namespace Teletext.Core.Settings;

/// <summary>What Teletext keeps between runs. Library paths are local data and never enter the repo.</summary>
public sealed record TeletextSettings
{
    public IReadOnlyList<LibraryRoot> Libraries { get; init; } = [];

    /// <summary>Leave 2160p HDR films out of the gaps. Those rips tend to carry subtitles.</summary>
    public bool SkipUhdHdrFilms { get; init; } = true;

    /// <summary>A full path, or a bare name looked up on PATH and in winget's links folder.</summary>
    public string FfprobePath { get; init; } = "ffprobe";

    /// <summary>The theme's phosphor: Amber, Green or Ice.</summary>
    public string Phosphor { get; init; } = "Amber";

    /// <summary>The theme's chassis: Beige or Graphite.</summary>
    public string Chassis { get; init; } = "Beige";

    public ScanOptions ScanOptions => new(SkipUhdHdrFilms);
}

/// <summary>Reads and writes <c>settings.json</c> in the data folder.</summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public SettingsStore(string path) => FilePath = path;

    public string FilePath { get; }

    /// <summary>The saved settings, or the defaults when the file is missing or unreadable.</summary>
    public TeletextSettings Load()
    {
        try
        {
            return File.Exists(FilePath)
                ? JsonSerializer.Deserialize<TeletextSettings>(File.ReadAllText(FilePath), Options) ?? new TeletextSettings()
                : new TeletextSettings();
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
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, Options));
        File.Move(temp, FilePath, overwrite: true);
    }
}
