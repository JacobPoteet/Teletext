namespace Teletext.Core.Media;

public enum StreamType
{
    Unknown,
    Video,
    Audio,
    Subtitle,
    Attachment,
    Data,
}

/// <summary>One stream from ffprobe's <c>streams</c> array.</summary>
public sealed record MediaStream
{
    public int Index { get; init; }
    public StreamType Type { get; init; }
    public string? CodecName { get; init; }
    public int? Width { get; init; }
    public int? Height { get; init; }

    /// <summary>ffprobe's <c>color_transfer</c>, such as <c>bt709</c> or <c>smpte2084</c>.</summary>
    public string? ColorTransfer { get; init; }

    /// <summary>True for an HDR transfer: PQ (HDR10, Dolby Vision) or HLG.</summary>
    public bool IsHdr => ColorTransfer is { } t
        && (t.Equals("smpte2084", StringComparison.OrdinalIgnoreCase) || t.Equals("arib-std-b67", StringComparison.OrdinalIgnoreCase));

    /// <summary>Average frames per second, from <c>avg_frame_rate</c> or else <c>r_frame_rate</c>.</summary>
    public double? FrameRate { get; init; }

    /// <summary>The <c>language</c> tag as the file gives it, such as <c>eng</c>, <c>en</c> or <c>und</c>.</summary>
    public string? Language { get; init; }

    /// <summary>The <c>title</c> tag, such as <c>Signs &amp; Songs</c> or <c>English (SDH)</c>.</summary>
    public string? Title { get; init; }

    /// <summary>Disposition <c>default</c>.</summary>
    public bool IsDefault { get; init; }

    /// <summary>Disposition <c>forced</c>.</summary>
    public bool IsForced { get; init; }

    /// <summary>Disposition <c>hearing_impaired</c>.</summary>
    public bool IsHearingImpaired { get; init; }

    /// <summary>True for cover art stored as a video stream (disposition <c>attached_pic</c>).</summary>
    public bool IsAttachedPicture { get; init; }
}

/// <summary>The parsed result of <c>ffprobe -show_format -show_streams -of json</c>.</summary>
public sealed record MediaInfo
{
    /// <summary>The path ffprobe was given, from <c>format.filename</c>.</summary>
    public string? FileName { get; init; }

    /// <summary>ffprobe's <c>format_name</c>, such as <c>matroska,webm</c>.</summary>
    public string FormatName { get; init; } = "";

    public double? DurationSeconds { get; init; }
    public long? SizeBytes { get; init; }
    public IReadOnlyList<MediaStream> Streams { get; init; } = Array.Empty<MediaStream>();

    /// <summary>Real video streams. Cover art pictures are left out.</summary>
    public IEnumerable<MediaStream> VideoStreams =>
        Streams.Where(s => s.Type == StreamType.Video && !s.IsAttachedPicture);

    public IEnumerable<MediaStream> AudioStreams => Streams.Where(s => s.Type == StreamType.Audio);

    public IEnumerable<MediaStream> SubtitleStreams => Streams.Where(s => s.Type == StreamType.Subtitle);

    /// <summary>The audio Plex plays first: the one marked default, or else the first.</summary>
    public MediaStream? MainAudio => AudioStreams.FirstOrDefault(s => s.IsDefault) ?? AudioStreams.FirstOrDefault();
}
