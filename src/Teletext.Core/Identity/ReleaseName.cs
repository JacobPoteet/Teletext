using System.Text.RegularExpressions;

namespace Teletext.Core.Identity;

/// <summary>Where a rip came from. Subtitles timed for one source drift on another.</summary>
public enum RipSource
{
    Unknown,
    Web,
    BluRay,
    Hdtv,
    Dvd,
}

/// <summary>
/// What a release name says about a rip. Reads both Sonarr and Radarr's quality tokens
/// (<c>WEBDL-1080p</c>, <c>[Bluray-2160p]</c>) and full scene names
/// (<c>Show.S01E01.1080p.AMZN.WEB-DL.DDP5.1.H.264-NTb</c>).
/// </summary>
/// <param name="Service">A streaming service code such as <c>AMZN</c> or <c>NF</c>, or empty.</param>
/// <param name="Group">The release group after the last dash, or empty.</param>
public sealed partial record ReleaseName(RipSource Source, string Resolution, string Service, string Group, bool IsRemux)
{
    public static ReleaseName None { get; } = new(RipSource.Unknown, "", "", "", false);

    // Services that appear in WEB release names, mapped to one spelling.
    private static readonly Dictionary<string, string> Services = new(StringComparer.OrdinalIgnoreCase)
    {
        ["AMZN"] = "AMZN", ["NF"] = "NF", ["DSNP"] = "DSNP", ["DSNY"] = "DSNP", ["ATVP"] = "ATVP", ["HMAX"] = "MAX",
        ["MAX"] = "MAX", ["HULU"] = "HULU", ["PCOK"] = "PCOK", ["PMTP"] = "PMTP", ["CRAV"] = "CRAV", ["iP"] = "iP",
        ["CR"] = "CR", ["FUNI"] = "FUNI", ["HIDI"] = "HIDI", ["STAN"] = "STAN", ["ROKU"] = "ROKU", ["APTV"] = "ATVP",
        ["PBS"] = "PBS", ["SHO"] = "SHO", ["STZ"] = "STZ", ["AMC"] = "AMC", ["CC"] = "CC", ["NBC"] = "NBC",
    };

    // Tokens a dash can precede that are not groups: codecs and audio tags at the end of a name.
    private static readonly HashSet<string> NotGroups = new(StringComparer.OrdinalIgnoreCase)
    {
        "DL", "Rip", "1080p", "2160p", "720p", "480p", "576p", "HD", "UHD", "264", "265", "x264", "x265", "HEVC", "AVC",
        "DTS", "MA", "HR", "TrueHD", "Atmos", "AAC", "AC3", "DDP", "DD", "HDR", "HDR10", "DV", "SDR", "REMUX", "WEB",
    };

    /// <summary>True when the two came from the same kind of source, so cuts and frame rates likely agree.</summary>
    public bool SameSource(ReleaseName other) => Source != RipSource.Unknown && Source == other.Source;

    public static ReleaseName Parse(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return None;
        }

        var text = Path.HasExtension(name) && name.Length - Path.GetExtension(name).Length > 0 && Path.GetExtension(name).Length <= 5
            ? Path.GetFileNameWithoutExtension(name)
            : name;
        var tokens = Split().Split(text).Where(t => t.Length > 0).ToList();

        var source = RipSource.Unknown;
        var remux = false;
        if (Web().IsMatch(text))
        {
            source = RipSource.Web;
        }
        else if (BluRay().IsMatch(text))
        {
            source = RipSource.BluRay;
        }
        else if (Hdtv().IsMatch(text))
        {
            source = RipSource.Hdtv;
        }
        else if (Dvd().IsMatch(text))
        {
            source = RipSource.Dvd;
        }

        if (Remux().IsMatch(text))
        {
            remux = true;
            if (source == RipSource.Unknown)
            {
                source = RipSource.BluRay;
            }
        }

        var resolution = ResolutionToken().Match(text) is { Success: true } r ? r.Groups[1].Value.ToLowerInvariant() + "p" : "";
        if (resolution.Length == 0 && UhdWord().IsMatch(text))
        {
            resolution = "2160p";
        }

        var service = tokens.Select(t => Services.TryGetValue(t, out var s) && (t.Length > 2 || t == "NF" || t == "iP" || t == "CR") ? s : null)
            .FirstOrDefault(s => s is not null) ?? "";

        return new ReleaseName(source, resolution, service, GroupOf(text), remux);
    }

    // Scene names end -GROUP, sometimes with a bracketed tag after: Name-GRP[rarbg].
    private static string GroupOf(string text)
    {
        var trimmed = Bracketed().Replace(text, "").Trim();
        var dash = trimmed.LastIndexOf('-');
        if (dash < 0 || dash == trimmed.Length - 1)
        {
            return "";
        }

        // " - " separates Plex and Sonarr name parts (Show - S01E01 - Title); a group follows the dash directly.
        if (char.IsWhiteSpace(trimmed[dash + 1]) || (dash > 0 && char.IsWhiteSpace(trimmed[dash - 1])))
        {
            return "";
        }

        var group = trimmed[(dash + 1)..].Trim();
        if (EpisodeCode().IsMatch(group) || group.Contains(' ') || group.Contains('.') || NotGroups.Contains(group) || ResolutionOnly().IsMatch(group))
        {
            return "";
        }

        return group;
    }

    [GeneratedRegex(@"^S\d{1,3}E\d{1,4}", RegexOptions.IgnoreCase)]
    private static partial Regex EpisodeCode();

    [GeneratedRegex(@"[\s\.\[\]\(\)_]+")]
    private static partial Regex Split();

    [GeneratedRegex(@"(?i)\bWEB[-\. ]?(DL|Rip)?\b|\bWEBDL\b|\bWEBRip\b")]
    private static partial Regex Web();

    [GeneratedRegex(@"(?i)\bBlu-?Ray\b|\bBDRip\b|\bBRRip\b|\bBDRemux\b|\bBD\b")]
    private static partial Regex BluRay();

    [GeneratedRegex(@"(?i)\bHDTV\b|\bPDTV\b|\bDSR\b")]
    private static partial Regex Hdtv();

    [GeneratedRegex(@"(?i)\bDVD(Rip|9|5)?\b")]
    private static partial Regex Dvd();

    [GeneratedRegex(@"(?i)\bREMUX\b")]
    private static partial Regex Remux();

    [GeneratedRegex(@"(?i)\b(2160|1080|720|576|480)[pi]\b")]
    private static partial Regex ResolutionToken();

    [GeneratedRegex(@"(?i)\b(UHD|4K)\b")]
    private static partial Regex UhdWord();

    [GeneratedRegex(@"\[[^\]]*\]$")]
    private static partial Regex Bracketed();

    [GeneratedRegex(@"(?i)^\d{3,4}p$")]
    private static partial Regex ResolutionOnly();
}
