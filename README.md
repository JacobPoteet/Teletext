# Teletext

A Windows desktop app that finds the shows and films in your Plex library with no English subtitles, then fetches an SRT that matches each rip and saves it beside the video, where Plex picks it up.

Status: v0.1 in progress. The deck scans your libraries and lists every video without English subtitles. Fetching arrives in v0.2.

## What it will do

- Scan your TV, film and anime folders and read each video's subtitle tracks, embedded and sidecar.
- List only what has a gap: no English track, image-only tracks (PGS, VobSub), signs-only anime tracks, or English only as ASS. 4K HDR films are skipped by default.
- Search OpenSubtitles.com and SubDL, and score each candidate against your file: hash, release group, WEB or Blu-ray source, frame rate and running time.
- Save `<video name>.en.srt` beside the video. Teletext never changes, moves or deletes a video, never overwrites an existing subtitle, and can undo anything it wrote.

The look comes from [ShrinkRay](https://github.com/JacobPoteet/ShrinkRay), its sibling app.

## Build from source

Requires Windows 10 or 11, the .NET 9 SDK and the .NET 8 runtime.

```powershell
dotnet build Teletext.sln -c Release
dotnet run --project src/Teletext.App
```

Teletext reads each video's streams with ffprobe. Install it with `winget install Gyan.FFmpeg`.

## License

MIT
