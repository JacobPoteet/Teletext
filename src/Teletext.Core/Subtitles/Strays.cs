using System.Text.RegularExpressions;
using Teletext.Core.Library;

namespace Teletext.Core.Subtitles;

/// <summary>
/// Finds SRT files Plex ignores because their names don't match a video: a release-named file
/// beside a film (<c>Film.1999.1080p.BluRay.x264.YIFY.srt</c>), or one in a <c>Subs</c> folder
/// (<c>Subs\English.srt</c>, <c>Subs\Show - S01E01\2_English.srt</c>). Teletext can rename one to
/// the Plex name, which costs no download.
/// </summary>
public static partial class Strays
{
    public const string SubsFolder = "Subs";

    /// <summary>
    /// Stray SRT files for <paramref name="videoPath"/>, likeliest English first.
    /// </summary>
    /// <param name="folders">Files in each folder of the title, keyed by folder path.</param>
    public static IReadOnlyList<string> For(string videoPath, LibraryKind kind, IReadOnlyDictionary<string, IReadOnlyList<string>> folders)
    {
        var folder = Path.GetDirectoryName(videoPath) ?? "";
        var stem = Path.GetFileNameWithoutExtension(videoPath);
        var siblings = Files(folders, folder);
        var videos = siblings.Where(IsVideo).ToList();
        var candidates = new List<string>();

        var loose = siblings.Where(f => IsSrt(f) && !videos.Any(v => Claims(v, f))).ToList();
        if (kind == LibraryKind.Film)
        {
            // With two versions of a film in one folder, a loose stray could belong to either.
            if (videos.Count(v => !FilmName.IsExtra(v)) == 1)
            {
                candidates.AddRange(loose);
                candidates.AddRange(Files(folders, Path.Combine(folder, SubsFolder)).Where(IsSrt));
            }
        }
        else
        {
            var code = EpisodeName.Parse(videoPath).Code;
            if (code.Length > 0)
            {
                candidates.AddRange(loose.Where(f => EpisodeName.Parse(f).Code.Equals(code, StringComparison.OrdinalIgnoreCase)));
            }
        }

        candidates.AddRange(Files(folders, Path.Combine(folder, SubsFolder, stem)).Where(IsSrt));
        return candidates
            .Where(f => !NamesOtherLanguage(f))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(NamesEnglish)
            .ThenBy(f => Path.GetFileName(f).Contains("forced", StringComparison.OrdinalIgnoreCase))
            .ThenBy(f => Path.GetFileName(f).Contains("sdh", StringComparison.OrdinalIgnoreCase))
            .ThenBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>True when the name carries a language word, such as <c>English</c> or <c>eng</c>.</summary>
    public static bool NamesEnglish(string path) => Tokens(path).Any(t => t.Length >= 3 && Language.Normalize(t) == Language.English);

    private static bool NamesOtherLanguage(string path) =>
        !NamesEnglish(path) && Tokens(path).Any(t => t.Length >= 3 && Language.IsKnown(t) && Language.Normalize(t) != Language.English);

    // Two-letter tokens are left out: "it" or "de" in a release name are rarely languages.
    private static IEnumerable<string> Tokens(string path) => NonLetters().Split(Path.GetFileNameWithoutExtension(path)).Where(t => t.Length > 0);

    private static bool Claims(string video, string subtitle)
    {
        var stem = Path.GetFileNameWithoutExtension(video);
        var name = Path.GetFileNameWithoutExtension(subtitle);
        return name.Equals(stem, StringComparison.OrdinalIgnoreCase) || name.StartsWith(stem + ".", StringComparison.OrdinalIgnoreCase);
    }

    private static IReadOnlyList<string> Files(IReadOnlyDictionary<string, IReadOnlyList<string>> folders, string folder) =>
        folders.TryGetValue(folder.TrimEnd('\\', '/'), out var files) ? files : [];

    private static bool IsSrt(string path) => Path.GetExtension(path).Equals(".srt", StringComparison.OrdinalIgnoreCase);

    private static bool IsVideo(string path) => LibraryScanner.VideoExtensions.Contains(Path.GetExtension(path));

    [GeneratedRegex(@"[^\p{L}]+")]
    private static partial Regex NonLetters();
}
