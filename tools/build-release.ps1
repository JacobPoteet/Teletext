<#
.SYNOPSIS
    Build the release download: a self-contained win-x64 zip.

.DESCRIPTION
    Publishes Teletext with the .NET runtime included, so users install no runtime, and writes
    the zip to artifacts\release. The release workflow runs this script; run it locally to check
    what a release will hold.

.PARAMETER Version
    Defaults to <Version> in Directory.Build.props.
#>
param([string]$Version)

$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot
if (-not $Version) {
    [xml]$props = Get-Content (Join-Path $root "Directory.Build.props") -Raw
    $Version = "$($props.Project.PropertyGroup.Version)".Trim()
}
if (-not $Version) { throw "No <Version> in Directory.Build.props, and no -Version given." }

$out = Join-Path $root "artifacts\release"
$publish = Join-Path $out "publish"
if (Test-Path $out) { Remove-Item $out -Recurse -Force }

dotnet publish (Join-Path $root "src\Teletext.App\Teletext.App.csproj") -c Release -r win-x64 `
    --self-contained --nologo -o $publish "-p:Version=$Version" -p:DebugType=none -p:DebugSymbols=false
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

# The libraries' XML documentation is for editors, not for users.
Remove-Item (Join-Path $publish "Teletext*.xml") -ErrorAction SilentlyContinue
Copy-Item (Join-Path $root "LICENSE") (Join-Path $publish "LICENSE.txt")

$zip = Join-Path $out "Teletext-$Version-win-x64.zip"
Compress-Archive -Path (Join-Path $publish "*") -DestinationPath $zip
Write-Host "Zip: $zip"
exit 0
