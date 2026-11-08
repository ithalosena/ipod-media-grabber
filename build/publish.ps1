# Publishes self-contained single-file builds for Windows, macOS and Linux.
# Usage (from the repo root):  pwsh ./build/publish.ps1            # all targets
#                              pwsh ./build/publish.ps1 win-x64     # one or more RIDs
param([string[]]$Rids = @('win-x64', 'win-arm64', 'osx-arm64', 'osx-x64', 'linux-x64', 'linux-arm64'))

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$proj = Join-Path $root 'src/IpodMediaGrabber/IpodMediaGrabber.csproj'
$dist = Join-Path $root 'dist'

foreach ($rid in $Rids) {
    $out = Join-Path $dist $rid
    Write-Host "==> $rid" -ForegroundColor Cyan
    if (Test-Path $out) { Remove-Item -Recurse -Force $out }
    dotnet publish $proj -c Release -r $rid -o $out -p:EnableSourceControlManagerQueries=false
    if ($LASTEXITCODE -ne 0) { throw "publish failed for $rid" }
    Get-ChildItem $out -Filter *.pdb | Remove-Item -Force   # stray native symbol files (SkiaSharp/HarfBuzz)

    if ($rid -like 'osx-*') {
        # Wrap in a minimal .app bundle so it can live in /Applications and open from Finder.
        $app = Join-Path $out 'iPod Media Grabber.app'
        $macos = Join-Path $app 'Contents/MacOS'
        $res = Join-Path $app 'Contents/Resources'
        New-Item -ItemType Directory -Force $macos | Out-Null
        New-Item -ItemType Directory -Force $res | Out-Null
        Get-ChildItem $out -File | Move-Item -Destination $macos
        Copy-Item (Join-Path $PSScriptRoot 'Info.plist') (Join-Path $app 'Contents/Info.plist')
        Copy-Item (Join-Path $root 'src/IpodMediaGrabber/Assets/icon.icns') (Join-Path $res 'icon.icns')
    }
}
Write-Host "Done. Output in $dist" -ForegroundColor Green
