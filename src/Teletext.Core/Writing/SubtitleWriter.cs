using Teletext.Core.Subtitles;

namespace Teletext.Core.Writing;

public enum WriteOutcome
{
    Written,

    /// <summary>A subtitle already sits at the Plex name. Teletext never overwrites one.</summary>
    TargetExists,

    /// <summary>The stray file to rename is gone.</summary>
    SourceMissing,
}

public sealed record WriteResult(WriteOutcome Outcome, string Target, LedgerEntry? Entry = null);

/// <summary>
/// Puts subtitles beside videos under the names Plex reads, and records each change in the
/// ledger. It never touches a video and never replaces a subtitle.
/// </summary>
public sealed class SubtitleWriter(ISubtitleFileSystem files, Ledger ledger)
{
    public const string TempSuffix = ".teletext.tmp";

    /// <summary><c>Show - S01E01.en.srt</c>, or <c>.en.sdh.srt</c> for a hearing-impaired track.</summary>
    public static string PlexName(string videoPath, TrackRole role = TrackRole.Full)
    {
        var folder = Path.GetDirectoryName(videoPath) ?? "";
        var stem = Path.GetFileNameWithoutExtension(videoPath);
        var tail = role == TrackRole.Sdh ? ".en.sdh.srt" : ".en.srt";
        return Path.Combine(folder, stem + tail);
    }

    /// <summary>
    /// Writes a downloaded subtitle through a temp file, so Plex never reads half of one.
    /// <paramref name="bytes"/> should already be cleaned with <see cref="SrtFile.Clean"/>.
    /// </summary>
    public WriteResult Write(string videoPath, byte[] bytes, TrackRole role, string source)
    {
        var target = PlexName(videoPath, role);
        if (files.Exists(target))
        {
            return new WriteResult(WriteOutcome.TargetExists, target);
        }

        // A temp file under Teletext's own suffix can only be left from a write that died.
        var temp = target + TempSuffix;
        if (files.Exists(temp))
        {
            files.Delete(temp);
        }

        files.CreateNew(temp, bytes);
        files.Move(temp, target);
        return new WriteResult(WriteOutcome.Written, target, ledger.Record(LedgerAction.Wrote, target, null, videoPath, bytes, source));
    }

    /// <summary>Renames a stray English subtitle to the Plex name, keeping its bytes as they are.</summary>
    public WriteResult Adopt(string videoPath, string strayPath)
    {
        var target = PlexName(videoPath);
        if (files.Exists(target))
        {
            return new WriteResult(WriteOutcome.TargetExists, target);
        }

        if (!files.Exists(strayPath))
        {
            return new WriteResult(WriteOutcome.SourceMissing, target);
        }

        var bytes = files.ReadAllBytes(strayPath);
        files.Move(strayPath, target);
        return new WriteResult(WriteOutcome.Written, target, ledger.Record(LedgerAction.Renamed, target, strayPath, videoPath, bytes, "stray"));
    }
}
