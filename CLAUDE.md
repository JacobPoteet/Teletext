# Teletext

Teletext is a Windows desktop app that finds the videos in a Plex library with no English
subtitles and fetches a matching SRT for each. It runs on demand, beside ShrinkRay, and shares
its cassette-futurism theme.

Follows the workflow standard in the user CLAUDE.md: squash merges, `/ship` to land a PR,
`/release` to cut one, bugs fixed when found. Deviations are listed at the end.

## What this is

Stack: WPF on .NET 8 (`net8.0-windows`) with ShrinkRay's custom theme, copied into
`src/Teletext.Theme` at ShrinkRay commit `4b5cf40` and renamed. External tools: ffprobe reads
the streams in each video, ffmpeg reads an embedded ASS track for conversion, and alass (optional,
not on winget) checks a download's timing against the audio. Each only reads the video. v0.2 talks to OpenSubtitles, SubDL, Plex, Sonarr and Radarr, each read-only except the provider downloads and Plex's refresh.

The wiki's Spec note holds the design: the coverage verdicts, providers, scoring, anime rules
and milestones. Read it before you add a feature.

| Project | Holds |
|---|---|
| `Teletext.Core` (`net8.0`) | Scanner, probe cache, verdicts, name parsing, settings (secrets sealed by `DpapiSecretBox`), catalogs (Plex, Sonarr, Radarr), providers, scoring, SRT handling, the ledger, the download budget and the queue |
| `Teletext.Theme` | The control kit: tokens, fonts, panels, readouts, keys |
| `Teletext.Gallery` | One window with every control |
| `Teletext.LiveCheck` (`tools/`) | Console check of the live providers and catalogs with the keys in a data folder |
| `Teletext.App` | The deck: gap list, title page (P888), search page (P889), readouts, service panel |

## Commands

Run dotnet from PowerShell. `global.json` pins the .NET 9 SDK and the tests run on the .NET 8
runtime, so install both.

```powershell
dotnet build Teletext.sln -c Release
dotnet test Teletext.sln -c Release
dotnet run --project src/Teletext.Gallery
dotnet run --project src/Teletext.App -- --data scratch\data
```

`tools/install-local.ps1` (GitView task "install") publishes this checkout to
`%LOCALAPPDATA%\Programs\Teletext` with a Start menu shortcut. It refuses while Teletext runs and
never touches the data folder.

The app takes `--data <folder>` for its settings, probe cache, log, ledger, download budget and
fetch queue (default `%LOCALAPPDATA%\Teletext`) and `--still` to turn off motion. Always pass `--data scratch\...`
when you run it, so Jacob's settings stay untouched.

The gallery takes `--phosphor Amber|Green|Ice`, `--chassis Beige|Graphite` and `--still`.
`Directory.Build.props` turns warnings into errors and holds `<Version>`, the only version file.

## Rules that hold across changes

| Rule | Why |
|---|---|
| Never modify, move or delete a video file | Teletext only adds subtitles. ShrinkRay owns the videos |
| Never overwrite an existing subtitle file. The one change Teletext makes to a subtitle it did not write is renaming a stray English SRT to the Plex name, recorded in the ledger | It may be a copy Jacob fixed by hand. Undo renames a stray back |
| Write a subtitle as `<name>.teletext.tmp` in the video's folder, then rename it | Plex treats a half-written SRT as a real one |
| Record every written or renamed file in the ledger with its hash. Undo deletes or renames back only while the hash still matches | Undo must never remove a file Teletext did not write, or one someone edited since |
| Name sidecars the Plex way: `<video stem>.en.srt`, `.en.sdh.srt`, `.en.forced.srt` | Plex reads only these names |
| Put every process, HTTP and file call in Core behind an interface | Tests run on fakes, with no network and no share |
| Keep API keys, the Plex token, share paths, hostnames and IPs out of tracked files | The repo is public. Settings live in `%LOCALAPPDATA%\Teletext`, secrets encrypted with DPAPI |
| Test against copies in a local folder under `scratch\` (gitignored) | Touch the real library only when Jacob asks |
| Spend provider downloads only on a candidate Jacob accepts or one that clears the auto-accept score | OpenSubtitles allows a free account 20 downloads a day. Searches are free |

Theme house rules carry over from ShrinkRay: phosphor is the only light, pair every lamp with a
word, scientifica at exactly 22 px, and only parts that move on real hardware animate. Signal red
marks only actions that delete, which in Teletext means Undo. The teletext page keeps to the
one phosphor too: Jacob chose that over broadcast teletext's seven colours.

## Verify a change

1. `dotnet build Teletext.sln -c Release` with no warnings.
2. `dotnet test Teletext.sln -c Release` with every test passing.
3. For theme changes, open the gallery and screenshot Amber on Beige and Green on Graphite.
   On-screen captures of WPF windows can come out white, so render off-screen to a
   `RenderTargetBitmap` as ShrinkRay's `CLAUDE.md` describes.
4. For scanner or verdict changes, scan a copied test library in `scratch\` that holds sidecars,
   embedded SRT, ASS, PGS, signs-only tracks and a 2160p HDR clip, and check every verdict.
   `sh tools/make-test-library.sh` (Git Bash, needs ffmpeg) builds one in `scratch\test-library`.
   It has every case but PGS, which ffmpeg cannot encode; use a real Blu-ray rip copy for that.
   It also holds stray SRTs: one loose TV stray, one `Subs\English.srt` film stray, and a
   Spanish sidecar that must not count as a stray. Rename one and Undo it to check the ledger.
5. For provider changes, run against the live APIs with Jacob's keys. He enters them in Setup
   with the GitView task "enter keys" (`--data scratch\live`). Then run `tools/Teletext.LiveCheck`
   (GitView task "live check") with real library file names. It searches for free, opens no video
   and writes nothing. `--download` fetches one subtitle to memory: say how many downloads it spent.

## Cutting a release

Run `/release`. The release PR bumps `<Version>` in `Directory.Build.props` and adds
`release-notes/vX.Y.Z.md`, written for users. After the squash merge, tag that commit `vX.Y.Z`.
`release.yml` fails a tag that differs from `<Version>` or has no notes file, then tests, builds a
self-contained win-x64 zip (`tools/build-release.ps1`), starts the unzipped exe, and publishes a
pre-release with the zip. A PR that touches the workflow, build script, version or notes runs the
package job without publishing.

## Documentation

The wiki holds the spec and the Decision Log. Its path goes in the gitignored
`.claude/wiki-path.local`.

## Deviations from the standard

None.
