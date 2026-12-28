# Builds a release folder:  dist\UtilityFinder\
#   UtilityFinder.exe                       launcher (self-contained, single file)
#   plugin\UtilityFinder\UtilityFinder.dll     CounterStrikeSharp plugin
#   plugin\UtilityFinder\mapdata\...        map data (from tools\export_mapdata.py), if present
# and zips it to dist\UtilityFinder.zip.
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$dist = Join-Path $root 'dist\UtilityFinder'
$running = Get-Process UtilityFinder -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$dist\*" }
if ($running) { throw "Close the UtilityFinder launcher first (it is running from $dist)." }
if (Test-Path $dist) { Remove-Item -Recurse -Force $dist }
New-Item -ItemType Directory -Force $dist | Out-Null

dotnet run --project (Join-Path $root 'tests\UtilityFinder.Checks') -c Release
if ($LASTEXITCODE -ne 0) { throw 'Self-checks failed.' }

dotnet publish (Join-Path $root 'src\UtilityFinder.Launcher') -c Release -o $dist
if ($LASTEXITCODE -ne 0) { throw 'Launcher build failed.' }

$pluginOut = Join-Path $dist 'plugin\UtilityFinder'
dotnet build (Join-Path $root 'src\UtilityFinder.Plugin') -c Release -o $pluginOut
if ($LASTEXITCODE -ne 0) { throw 'Plugin build failed.' }
# CounterStrikeSharp provides its own API dll on the server.
Get-ChildItem $pluginOut -Filter 'CounterStrikeSharp.API.*' | Remove-Item -Force
Get-ChildItem $pluginOut -Filter '*.pdb' | Remove-Item -Force
Get-ChildItem $dist -Filter '*.pdb' | Remove-Item -Force

$mapdata = Join-Path $root 'mapdata'
if (Test-Path $mapdata) {
    Copy-Item -Recurse $mapdata (Join-Path $pluginOut 'mapdata')
} else {
    Write-Warning 'No map data (mapdata folder). Spawn timing, sightlines and wall anchoring will be unavailable. See tools\export_mapdata.py.'
}

$zip = Join-Path $root 'dist\UtilityFinder.zip'
if (Test-Path $zip) { Remove-Item $zip }
Compress-Archive -Path $dist -DestinationPath $zip
Write-Host "Release: $zip"
