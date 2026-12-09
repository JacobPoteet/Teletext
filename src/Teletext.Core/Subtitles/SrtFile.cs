using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Teletext.Core.Subtitles;

/// <summary>One timed block of an SRT file.</summary>
public sealed record SrtCue(TimeSpan Start, TimeSpan End, string Text);

/// <summary>
/// Reads and writes SRT text. Subtitle sites serve files in any encoding with any line endings,
/// and some slip advertising cues in. Teletext writes back clean UTF-8.
/// </summary>
public static partial class SrtFile
{
    private static readonly Encoding StrictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    // Cues that advertise a site or ask for a donation, not dialogue.
    private static readonly string[] AdMarks =
    [
        "opensubtitles", "subdl.com", "advertise your product", "become vip member", "support us and become",
        "subtitles by", "subtitle by", "synced and corrected by", "sync and corrections by", "addic7ed", "subscene",
        "yifysubtitles", "osdb.link", "api.opensubtitles",
    ];

    // Common short English words. Dialogue in English is thick with them; other languages are not.
    private static readonly HashSet<string> EnglishWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "you", "i", "to", "a", "and", "it", "is", "of", "that", "what", "in", "me", "we", "this", "my",
        "your", "don't", "i'm", "it's", "no", "have", "be", "do", "not", "for", "know", "on", "was", "he", "are",
        "with", "just", "get", "can", "all", "here", "there", "go", "so", "oh", "yeah", "right", "come", "they",
    };

    static SrtFile() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    /// <summary>Text from a downloaded file: UTF-8 or UTF-16 by their marks, else UTF-8, else Windows-1252.</summary>
    public static string Decode(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        }

        try
        {
            return StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.GetEncoding(1252).GetString(bytes);
        }
    }

    public static IReadOnlyList<SrtCue> Parse(string text)
    {
        var cues = new List<SrtCue>();
        var blocks = BlankLine().Split(text.Replace("\r\n", "\n").Replace('\r', '\n').Trim());
        foreach (var block in blocks)
        {
            var lines = block.Split('\n');
            var timing = Array.FindIndex(lines, l => l.Contains("-->", StringComparison.Ordinal));
            if (timing < 0)
            {
                continue;
            }

            var match = Timing().Match(lines[timing]);
            if (!match.Success)
            {
                continue;
            }

            var body = string.Join("\n", lines.Skip(timing + 1)).Trim();
            cues.Add(new SrtCue(Time(match, 1), Time(match, 5), body));
        }

        return cues;
    }

    /// <summary>Numbered cues with CRLF line endings, as players expect.</summary>
    public static string Format(IEnumerable<SrtCue> cues)
    {
        var builder = new StringBuilder();
        var number = 1;
        foreach (var cue in cues)
        {
            builder.Append(number++.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
            builder.Append(Stamp(cue.Start)).Append(" --> ").Append(Stamp(cue.End)).Append("\r\n");
            builder.Append(cue.Text.Replace("\n", "\r\n")).Append("\r\n\r\n");
        }

        return builder.ToString();
    }

    public static bool IsAd(SrtCue cue) => AdMarks.Any(m => cue.Text.Contains(m, StringComparison.OrdinalIgnoreCase));

    /// <summary>A downloaded file made ready to write: decoded, ad cues dropped, renumbered, UTF-8 without a mark.</summary>
    public static byte[] Clean(byte[] downloaded)
    {
        var cues = Parse(Decode(downloaded)).Where(c => !IsAd(c) && c.Text.Length > 0);
        return StrictUtf8.GetBytes(Format(cues));
    }

    /// <summary>The end of the last cue, or zero for a file with none.</summary>
    public static TimeSpan LastCueEnd(IReadOnlyList<SrtCue> cues) => cues.Count == 0 ? TimeSpan.Zero : cues.Max(c => c.End);

    /// <summary>True when at least a fifth of the words are common English ones.</summary>
    public static bool LooksEnglish(IReadOnlyList<SrtCue> cues)
    {
        var words = cues
            .SelectMany(c => WordSplit().Split(TagStrip().Replace(c.Text, " ")))
            .Where(w => w.Length > 0)
            .Take(4000)
            .ToList();
        return words.Count >= 20 && words.Count(EnglishWords.Contains) >= words.Count / 5;
    }

    private static TimeSpan Time(Match m, int first) => new(
        0,
        int.Parse(m.Groups[first].Value, CultureInfo.InvariantCulture),
        int.Parse(m.Groups[first + 1].Value, CultureInfo.InvariantCulture),
        int.Parse(m.Groups[first + 2].Value, CultureInfo.InvariantCulture),
        int.Parse(m.Groups[first + 3].Value.PadRight(3, '0')[..3], CultureInfo.InvariantCulture));

    private static string Stamp(TimeSpan t) =>
        string.Create(CultureInfo.InvariantCulture, $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00},{t.Milliseconds:000}");

    [GeneratedRegex(@"\n[ \t]*\n+")]
    private static partial Regex BlankLine();

    [GeneratedRegex(@"(\d{1,3}):(\d{2}):(\d{2})[,.](\d{1,3})\s*-->\s*(\d{1,3}):(\d{2}):(\d{2})[,.](\d{1,3})")]
    private static partial Regex Timing();

    [GeneratedRegex(@"[^\p{L}']+")]
    private static partial Regex WordSplit();

    [GeneratedRegex(@"<[^>]*>|\{[^}]*\}")]
    private static partial Regex TagStrip();
}
