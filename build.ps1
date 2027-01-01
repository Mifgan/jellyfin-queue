# Runs the unit checks, builds in a .NET container and writes the release straight into Releases.
# Needs Docker Desktop running. Raise <Version> in src\Jellyfin.Plugin.Queue.csproj before a new release.
# With a feed address (-FeedBase, or the one saved in feed-url.txt) it also writes the update feed.
param([string]$FeedBase, [string]$FeedDir)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
# The shared Releases folder of the workspace, which holds this project in a group folder, or release/ in a plain clone.
$releases = Join-Path (Split-Path (Split-Path $root)) 'Releases'
if (-not (Test-Path $releases)) { $releases = Join-Path $root 'release'; New-Item -ItemType Directory -Force $releases | Out-Null }
[xml]$project = Get-Content (Join-Path $root 'src\Jellyfin.Plugin.Queue.csproj')
$version = $project.Project.PropertyGroup.Version
$targetAbi = '12.3.0.0'
$addressFile = Join-Path $root 'feed-url.txt'
if (-not $FeedBase -and (Test-Path $addressFile)) { $FeedBase = (Get-Content $addressFile -TotalCount 1).Trim() }
if (-not $FeedDir) { $FeedDir = Join-Path $root 'feed' }

# Every release needs its own note. The plugin page shows them all, newest first.
$notes = ((Get-Content (Join-Path $root 'CHANGELOG.md') -Raw) -replace '^# Changelog\s*', '').Trim()
if ($notes -notmatch "(?m)^## $([regex]::Escape($version))\s*$") { throw "CHANGELOG.md has no note for $version." }

$stage = Join-Path $env:TEMP "jellyfin-queue-$version"
if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
New-Item -ItemType Directory -Force $stage | Out-Null

docker run --rm -v "${root}:/work:ro" -v "${stage}:/out" mcr.microsoft.com/dotnet/sdk:10.0 sh -c "cp -r /work /tmp/w && cd /tmp/w && dotnet run --project tests/ScanTracker.Tests.csproj -c Release && dotnet publish src -c Release -o /tmp/pub --nologo -v q && cp /tmp/pub/Jellyfin.Plugin.Queue.dll /out/"
if ($LASTEXITCODE -ne 0) { throw 'Build or unit checks failed. Nothing was released.' }

$meta = [ordered]@{
    guid = '6f0d0c52-3a8e-4a57-9d1b-7b2f4f7c1e90'
    name = 'Queue'
    description = 'Shows what Jellyfin is working on that has no dashboard of its own: library scans and refreshes you start yourself, with time left, the refresh queue and subtitle downloads. Scheduled tasks are left out. Source: https://github.com/Mifgan/jellyfin-queue'
    overview = 'Manual scans and refreshes, the refresh queue and subtitle downloads.'
    category = 'General'
    owner = 'Mifgan'
    version = "$version.0"
    changelog = $notes
    targetAbi = $targetAbi
    framework = 'net10.0'
    status = 'Active'
    autoUpdate = $true
    assemblies = @('Jellyfin.Plugin.Queue.dll')
}
$meta | ConvertTo-Json | Set-Content -Encoding ascii (Join-Path $stage 'meta.json')

$zip = Join-Path $releases "Jellyfin-Queue-v$version.zip"
Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip -Force
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::OpenRead($zip)
$names = $archive.Entries.Name | Sort-Object
$archive.Dispose()
if (($names -join ',') -ne 'Jellyfin.Plugin.Queue.dll,meta.json') { throw "Unexpected release contents: $names" }
Get-ChildItem $releases -Filter 'Jellyfin-Queue-v*.zip' | Where-Object FullName -ne $zip | Remove-Item
Remove-Item -Recurse -Force $stage
Write-Host "Released $zip"

if ($FeedBase) {
    New-Item -ItemType Directory -Force $FeedDir | Out-Null
    Get-ChildItem $FeedDir -Filter 'Jellyfin-Queue-v*.zip' | Remove-Item
    Copy-Item $zip $FeedDir
    $package = [ordered]@{
        guid = $meta.guid
        name = $meta.name
        description = $meta.description
        overview = $meta.overview
        owner = $meta.owner
        category = $meta.category
        versions = @([ordered]@{
                version = $meta.version
                changelog = $notes
                targetAbi = $targetAbi
                sourceUrl = "$($FeedBase.TrimEnd('/'))/Jellyfin-Queue-v$version.zip"
                checksum = (Get-FileHash $zip -Algorithm MD5).Hash.ToLowerInvariant()
                timestamp = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
            })
    }
    ConvertTo-Json -InputObject @($package) -Depth 5 | Set-Content -Encoding ascii (Join-Path $FeedDir 'manifest.json')
    Write-Host "Wrote the update feed to $FeedDir"
}
