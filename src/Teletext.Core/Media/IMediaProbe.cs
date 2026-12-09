namespace Teletext.Core.Media;

/// <summary>Reads a file's container and streams. The real one runs ffprobe.</summary>
public interface IMediaProbe
{
    /// <summary>Reads the container and stream headers. Fast enough for a library scan.</summary>
    Task<MediaInfo> ProbeAsync(string path, CancellationToken cancellationToken);
}
