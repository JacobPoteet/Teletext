# Teletext

A Windows desktop app that finds the shows and films in your Plex library with no English subtitles, then fetches an SRT that matches each rip and saves it beside the video, where Plex picks it up.

Status: v0.3.0, a pre-release. The deck scans your libraries, lists every video without English subtitles, and fetches or renames a subtitle for the one you pick.

## What it does

- Scans your TV, film and anime folders and reads each video's subtitle tracks, embedded and sidecar.
- Lists only what has a gap: no English track, image-only tracks (PGS, VobSub), signs-only anime tracks, or English only as ASS. An ASS track stays; Teletext adds an SRT beside it.
- Spots a stray English SRT near a video under a name Plex ignores, such as `Subs\English.srt`, and renames it to the Plex name. That costs no download.
- Searches OpenSubtitles.com and SubDL, and scores each candidate against your file: hash, release group, WEB or Blu-ray source, frame rate and running time. Sonarr and Radarr supply the original release name when the file name lost it.
- Converts an English ASS track already inside the video to SRT when that is the gap, with no download. Signs, songs and karaoke lines drop out.
- Checks a download's timing against the video's audio with [alass](https://github.com/kaegi/alass), when installed, and keeps the shift only when it looks sane.
- Saves `<video name>.en.srt` beside the video and asks Plex to refresh that item.
- **Batch** fills every gap on a title's page: strays first, then any pick that scores 80 or more. Lower scores wait for you.
- Counts the 20 downloads a free OpenSubtitles account gets each day. A pick past the limit waits in a queue, and Teletext works through it the next time you open the app.

Teletext never changes, moves or deletes a video and never overwrites a subtitle. Undo (Ctrl+Z) deletes what it wrote, or renames a stray back, as long as nobody edited the file since.

## Install

Download the zip from the [latest release](https://github.com/JacobPoteet/Teletext/releases/latest), unzip it anywhere and run `Teletext.exe`. It includes .NET. The files are unsigned, so Windows SmartScreen may ask you to confirm.

Or build this checkout and install it for your user with a Start menu shortcut. Rerun it after you pull to pick up new changes. Your settings and keys stay where they are:

```powershell
powershell -ExecutionPolicy Bypass -File tools/install-local.ps1
```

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

Teletext reads each video's streams with ffprobe and converts ASS tracks with ffmpeg. Install both with `winget install Gyan.FFmpeg`. For the timing check, put `alass-cli.exe` from the [alass releases](https://github.com/kaegi/alass/releases) on your PATH.

## License

MIT
