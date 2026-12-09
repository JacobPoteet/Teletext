<#
.SYNOPSIS
    Build Teletext from this checkout and install it for the current user.

.DESCRIPTION
    Publishes the app in Release, mirrors it into %LOCALAPPDATA%\Programs\Teletext and adds a
    Start menu shortcut. Run it again after pulling to pick up new changes; no version bump or
    release is involved. Needs the .NET 8 desktop runtime, which the build machine has.

    The install folder holds program files only. Settings, keys, the probe cache, the ledger,
    the download budget, the queue and the skip list live in %LOCALAPPDATA%\Teletext, which
    this script never touches, so a reinstall keeps them and Undo still works.

    The script refuses to run while Teletext is open, since Windows locks a running exe.

.PARAMETER Launch
    Start Teletext once the install finishes.
#>
param([switch]$Launch)

$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root "src\Teletext.App\Teletext.App.csproj"
$staging = Join-Path $root "artifacts\local-install"
$target = Join-Path $env:LOCALAPPDATA "Programs\Teletext"
$exe = Join-Path $target "Teletext.exe"

$running = Get-Process -Name Teletext -ErrorAction SilentlyContinue
if ($running) {
    Write-Host "Teletext is running (PID $($running.Id -join ', ')). Close it first." -ForegroundColor Yellow
    exit 1
}

$commit = (git -C $root rev-parse --short HEAD).Trim()
$branch = (git -C $root branch --show-current).Trim()
$dirty = [bool](git -C $root status --porcelain)
$label = if ($dirty) { "$commit with uncommitted changes" } else { $commit }

Write-Host "Publishing Teletext from $branch at $label..." -ForegroundColor Cyan
if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }
# SourceRevisionId lands in the assembly's informational version, so the installed exe records
# which commit it came from.
dotnet publish $project -c Release -o $staging --nologo -p:SourceRevisionId=$commit
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

# /MIR removes files a newer build no longer ships. Robocopy exit codes below 8 mean success.
robocopy $staging $target /MIR /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) {
    Write-Error "Copying into $target failed (robocopy exit $LASTEXITCODE)."
    exit 1
}

Set-Content -Path (Join-Path $target "install.txt") -Encoding ASCII -Value @(
    "branch: $branch"
    "commit: $label"
    "installed: $(Get-Date -Format 'yyyy-MM-dd HH:mm')"
)

$shortcut = Join-Path ([Environment]::GetFolderPath("Programs")) "Teletext.lnk"
$shell = New-Object -ComObject WScript.Shell
$link = $shell.CreateShortcut($shortcut)
$link.TargetPath = $exe
$link.WorkingDirectory = $target
$link.Description = "Find and fill English subtitle gaps in a Plex library"
$link.Save()

Write-Host "Installed $label to $target. Start menu: Teletext." -ForegroundColor Green

if ($Launch) { Start-Process $exe -WorkingDirectory $target }
exit 0
