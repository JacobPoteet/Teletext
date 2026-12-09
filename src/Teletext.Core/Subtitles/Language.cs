namespace Teletext.Core.Subtitles;

/// <summary>
/// Turns the language a file or a sidecar name gives (<c>eng</c>, <c>en</c>, <c>English</c>) into
/// one code, so <c>eng</c> and <c>en</c> compare equal. Unknown and missing tags become <see cref="Undetermined"/>.
/// </summary>
public static class Language
{
    public const string English = "en";
    public const string Japanese = "ja";
    public const string Undetermined = "und";

    // ISO 639-2 (both B and T forms), 639-1 and English names for the languages a Plex library tends to hold.
    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["en"] = "en", ["eng"] = "en", ["english"] = "en",
        ["ja"] = "ja", ["jpn"] = "ja", ["jap"] = "ja", ["japanese"] = "ja",
        ["es"] = "es", ["spa"] = "es", ["spanish"] = "es",
        ["fr"] = "fr", ["fre"] = "fr", ["fra"] = "fr", ["french"] = "fr",
        ["de"] = "de", ["ger"] = "de", ["deu"] = "de", ["german"] = "de",
        ["it"] = "it", ["ita"] = "it", ["italian"] = "it",
        ["pt"] = "pt", ["por"] = "pt", ["portuguese"] = "pt",
        ["zh"] = "zh", ["chi"] = "zh", ["zho"] = "zh", ["chinese"] = "zh",
        ["ko"] = "ko", ["kor"] = "ko", ["korean"] = "ko",
        ["ru"] = "ru", ["rus"] = "ru", ["russian"] = "ru",
        ["nl"] = "nl", ["dut"] = "nl", ["nld"] = "nl", ["dutch"] = "nl",
        ["sv"] = "sv", ["swe"] = "sv", ["swedish"] = "sv",
        ["ar"] = "ar", ["ara"] = "ar", ["arabic"] = "ar",
        ["hi"] = "hi", ["hin"] = "hi", ["hindi"] = "hi",
        ["pl"] = "pl", ["pol"] = "pl", ["polish"] = "pl",
        ["und"] = Undetermined, ["unk"] = Undetermined, ["mis"] = Undetermined, ["zxx"] = Undetermined,
    };

    /// <summary>The code for a tag, or <see cref="Undetermined"/> when it is empty or unknown.</summary>
    public static string Normalize(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
        {
            return Undetermined;
        }

        var trimmed = tag.Trim();
        if (Aliases.TryGetValue(trimmed, out var code))
        {
            return code;
        }

        // Region forms such as en-US or pt_BR.
        var dash = trimmed.IndexOfAny(['-', '_']);
        if (dash > 0 && Aliases.TryGetValue(trimmed[..dash], out code))
        {
            return code;
        }

        // Any other two or three letter code stands for itself.
        return trimmed.Length is 2 or 3 && trimmed.All(char.IsAsciiLetter) ? trimmed.ToLowerInvariant() : Undetermined;
    }

    /// <summary>True when the tag reads as a language, so a sidecar token like <c>en</c> is not taken for a flag.</summary>
    public static bool IsKnown(string token) => Aliases.ContainsKey(token) && Aliases[token] != Undetermined;

    public static bool IsEnglish(string? tag) => Normalize(tag) == English;
}
