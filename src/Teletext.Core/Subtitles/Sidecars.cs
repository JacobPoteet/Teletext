namespace Teletext.Core.Subtitles;

/// <summary>
/// Finds the subtitle files Plex pairs with a video: files in the same folder whose name is the
/// video's name, then optional tokens such as <c>.en</c>, <c>.forced</c> or <c>.sdh</c>, then a
/// subtitle extension. <c>Film (1999).en.forced.srt</c> belongs to <c>Film (1999).mkv</c>.
/// </summary>
public static class Sidecars
{
    /// <summary>Subtitle file extensions, and whether each holds text or pictures.</summary>
    public static readonly IReadOnlyDictionary<string, TrackFormat> Extensions = new Dictionary<string, TrackFormat>(StringComparer.OrdinalIgnoreCase)
    {
        [".srt"] = TrackFormat.Text,
        [".ass"] = TrackFormat.Text,
        [".ssa"] = TrackFormat.Text,
        [".vtt"] = TrackFormat.Text,
        [".smi"] = TrackFormat.Text,
        [".sub"] = TrackFormat.Text,
        [".idx"] = TrackFormat.Image,
        [".sup"] = TrackFormat.Image,
    };

    private static readonly HashSet<string> ForcedTokens = new(StringComparer.OrdinalIgnoreCase) { "forced", "foreign" };
    private static readonly HashSet<string> SdhTokens = new(StringComparer.OrdinalIgnoreCase) { "sdh", "cc", "hi" };
    private static readonly HashSet<string> IgnoredTokens = new(StringComparer.OrdinalIgnoreCase) { "default" };

    public static bool IsSubtitleFile(string path) => Extensions.ContainsKey(Path.GetExtension(path));

    /// <summary>The sidecar tracks for <paramref name="videoPath"/> among the files in its folder.</summary>
    public static IReadOnlyList<SubtitleTrack> For(string videoPath, IEnumerable<string> folderFiles)
    {
        var videoStem = Path.GetFileNameWithoutExtension(videoPath);
        var files = folderFiles.ToList();
        var tracks = new List<SubtitleTrack>();
        foreach (var file in files)
        {
            var extension = Path.GetExtension(file);
            if (!Extensions.TryGetValue(extension, out var format))
            {
                continue;
            }

            // A .sub beside an .idx of the same name is the VobSub picture data; the .idx stands for the pair.
            if (extension.Equals(".sub", StringComparison.OrdinalIgnoreCase)
                && files.Any(f => f.Equals(Path.ChangeExtension(file, ".idx"), StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var stem = Path.GetFileNameWithoutExtension(file);
            string rest;
            if (stem.Equals(videoStem, StringComparison.OrdinalIgnoreCase))
            {
                rest = "";
            }
            else if (stem.StartsWith(videoStem + ".", StringComparison.OrdinalIgnoreCase))
            {
                rest = stem[(videoStem.Length + 1)..];
            }
            else
            {
                continue;
            }

            tracks.Add(Read(file, rest, format));
        }

        return tracks;
    }

    // Plex reads the first token as the language: Film.hi.srt is Hindi, Film.en.hi.srt is English SDH.
    private static SubtitleTrack Read(string file, string tokens, TrackFormat format)
    {
        var parts = tokens.Split('.', StringSplitOptions.RemoveEmptyEntries);
        var language = Language.Undetermined;
        var forced = false;
        var sdh = false;
        for (var i = 0; i < parts.Length; i++)
        {
            var part = parts[i];
            if (ForcedTokens.Contains(part))
            {
                forced = true;
            }
            else if (i > 0 && SdhTokens.Contains(part))
            {
                sdh = true;
            }
            else if (part.Equals("sdh", StringComparison.OrdinalIgnoreCase) || part.Equals("cc", StringComparison.OrdinalIgnoreCase))
            {
                sdh = true;
            }
            else if (!IgnoredTokens.Contains(part) && language == Language.Undetermined)
            {
                language = Language.Normalize(part);
            }
        }

        var role = forced ? TrackRole.Forced : sdh ? TrackRole.Sdh : TrackRole.Full;
        var codec = Path.GetExtension(file).TrimStart('.').ToLowerInvariant();
        return new SubtitleTrack(TrackSource.Sidecar, language, format, role, codec, Path.GetFileName(file));
    }
}
