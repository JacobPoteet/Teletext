using System.Globalization;
using System.Text.RegularExpressions;

namespace Teletext.Core.Subtitles;

/// <summary>
/// Turns styled ASS or SSA into plain SRT cues. Dialogue survives; styling does not. Lines that only
/// make sense on screen at a place (signs, karaoke, drawings, songs) are dropped, since an SRT
/// would show them at the bottom as a jumble.
/// </summary>
public static partial class AssFile
{
    /// <summary>The dialogue in <paramref name="ass"/> as SRT cues, sorted, with lines shown together joined.</summary>
    public static IReadOnlyList<SrtCue> ToSrtCues(string ass)
    {
        var columns = DefaultColumns;
        var inEvents = false;
        var cues = new List<SrtCue>();
        foreach (var raw in ass.ReplaceLineEndings("\n").Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith('['))
            {
                inEvents = line.Equals("[Events]", StringComparison.OrdinalIgnoreCase);
                continue;
            }

            if (!inEvents)
            {
                continue;
            }

            if (line.StartsWith("Format:", StringComparison.OrdinalIgnoreCase))
            {
                columns = line[7..].Split(',').Select(c => c.Trim()).ToList();
                continue;
            }

            if (!line.StartsWith("Dialogue:", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (Read(line[9..], columns) is { } cue)
            {
                cues.Add(cue);
            }
        }

        return Merge(cues);
    }

    /// <summary>True for a style or actor name that marks signs, songs or credits rather than speech.</summary>
    public static bool IsSignStyle(string name) => SignWord().IsMatch(name) || OpeningOrEnding().IsMatch(name);

    private static readonly List<string> DefaultColumns = ["Layer", "Start", "End", "Style", "Name", "MarginL", "MarginR", "MarginV", "Effect", "Text"];

    private static SrtCue? Read(string body, List<string> columns)
    {
        // Text is the last column and may hold commas, so split only as far as it.
        var fields = body.Split(',', columns.Count);
        if (fields.Length < columns.Count)
        {
            return null;
        }

        string Field(string name)
        {
            var i = columns.FindIndex(c => c.Equals(name, StringComparison.OrdinalIgnoreCase));
            return i >= 0 ? fields[i].Trim() : "";
        }

        // A character can be called Ed, so the OP and ED style names do not apply to the actor field.
        if (IsSignStyle(Field("Style")) || SignWord().IsMatch(Field("Name")) || Field("Effect").Length > 0)
        {
            return null;
        }

        var text = fields[^1];
        if (PlacedOrDrawn().IsMatch(text))
        {
            return null;
        }

        text = Overrides().Replace(text, "")
            .Replace("\\N", "\n", StringComparison.Ordinal)
            .Replace("\\n", "\n", StringComparison.Ordinal)
            .Replace("\\h", " ", StringComparison.Ordinal);
        text = string.Join("\n", text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0));
        if (text.Length == 0 || Time(Field("Start")) is not { } start || Time(Field("End")) is not { } end || end <= start)
        {
            return null;
        }

        return new SrtCue(start, end, text);
    }

    // Lines shown at the same moment become one cue, as an SRT player shows one block at a time.
    private static IReadOnlyList<SrtCue> Merge(List<SrtCue> cues)
    {
        var merged = new List<SrtCue>();
        foreach (var group in cues.GroupBy(c => (c.Start, c.End)).OrderBy(g => g.Key.Start).ThenBy(g => g.Key.End))
        {
            var lines = group.SelectMany(c => c.Text.Split('\n')).Distinct().ToList();
            merged.Add(new SrtCue(group.Key.Start, group.Key.End, string.Join("\n", lines)));
        }

        return merged;
    }

    /// <summary>ASS time: <c>H:MM:SS.cc</c>.</summary>
    private static TimeSpan? Time(string text) =>
        TimeSpan.TryParseExact(text, [@"h\:mm\:ss\.ff", @"h\:mm\:ss\.fff", @"hh\:mm\:ss\.ff"], CultureInfo.InvariantCulture, out var t) ? t : null;

    [GeneratedRegex(@"\{[^}]*\}")]
    private static partial Regex Overrides();

    // \pos and \move pin a line to a place; \p draws shapes; \k is karaoke timing.
    [GeneratedRegex(@"\{[^}]*\\(pos|move|org|p[1-9]|k[fo]?\d|K\d)[^}]*\}")]
    private static partial Regex PlacedOrDrawn();

    [GeneratedRegex(@"sign|song|kara|lyric|credit|title|insert|note", RegexOptions.IgnoreCase)]
    private static partial Regex SignWord();

    [GeneratedRegex(@"^(op|ed)([\W_\d]|$)", RegexOptions.IgnoreCase)]
    private static partial Regex OpeningOrEnding();
}
