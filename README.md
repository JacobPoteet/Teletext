# Teletext

A Windows desktop app that finds the shows and films in your Plex library with no English subtitles, then fetches an SRT that matches each rip and saves it beside the video, where Plex picks it up.

Status: v0.2 in progress. The deck scans your libraries, lists every video without English subtitles, and fetches or renames a subtitle for the one you pick.

## What it does

- Scans your TV, film and anime folders and reads each video's subtitle tracks, embedded and sidecar.
- Lists only what has a gap: no English track, image-only tracks (PGS, VobSub), signs-only anime tracks, or English only as ASS. An ASS track stays; Teletext adds an SRT beside it.
- Spots a stray English SRT near a video under a name Plex ignores, such as `Subs\English.srt`, and renames it to the Plex name. That costs no download.
- Searches OpenSubtitles.com and SubDL, and scores each candidate against your file: hash, release group, WEB or Blu-ray source, frame rate and running time. Sonarr and Radarr supply the original release name when the file name lost it.
- Saves `<video name>.en.srt` beside the video and asks Plex to refresh that item.
- Counts the 20 downloads a free OpenSubtitles account gets each day. A pick past the limit waits in a queue, and Teletext works through it the next time you open the app.

Teletext never changes, moves or deletes a video and never overwrites a subtitle. Undo (Ctrl+Z) deletes what it wrote, or renames a stray back, as long as nobody edited the file since.

## Setup

Open **Setup** and fill in the services you use. Every row is optional.

| Service | What to enter | What it adds |
|---|---|---|
| OpenSubtitles | API key from opensubtitles.com (Consumers), your username and password | Search, and 20 downloads a day |
| SubDL | API key from subdl.com | Search and downloads |
| Plex | Server address and token | Ids for better searches, and a refresh after each write |
| Sonarr, Radarr | Address and API key | The release name each file came from |

Keys and passwords stay in `%LOCALAPPDATA%\Teletext\settings.json`, sealed with Windows DPAPI so only your account on this PC can read them.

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
