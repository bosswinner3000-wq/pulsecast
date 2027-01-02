<#
.SYNOPSIS
Packaging step. Downloads the LGPL FFmpeg build pinned in scripts/ffmpeg-bundle.json, verifies
its hashes, license flags, and capabilities, and writes the bundle to OutputDirectory.
The app itself never downloads FFmpeg. See docs/FFMPEG.md.
#>
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$Config = (Join-Path $PSScriptRoot 'ffmpeg-bundle.json')
)
$ErrorActionPreference = 'Stop'

$pin = Get-Content -Raw $Config | ConvertFrom-Json
$files = @($pin.files.PSObject.Properties)
if ($pin.license -ne 'LGPL') { throw 'Config license must be LGPL.' }
foreach ($key in 'licenseName', 'version', 'source', 'archiveUrl', 'archiveSha256', 'sourceUrl', 'buildScriptsUrl') {
    if (-not $pin.$key) { throw "$Config is missing $key." }
}
foreach ($name in 'ffmpeg.exe', 'LICENSE.txt') { if ($files.Name -notcontains $name) { throw "Config must pin $name." } }
if (Test-Path -LiteralPath $OutputDirectory) { throw "$OutputDirectory already exists." }

$cache = Join-Path (Split-Path -Parent $PSScriptRoot) '.work\ffmpeg-cache'
New-Item -ItemType Directory -Force $cache | Out-Null

function Test-Hash($path, $expected) {
    (Test-Path -LiteralPath $path -PathType Leaf) -and (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -eq $expected
}
function Get-Pinned($url, $sha256) {
    if ($sha256 -notmatch '^[0-9a-fA-F]{64}$') { throw "Invalid SHA-256 for $url." }
    if (([Uri]$url).Scheme -ne 'https') { throw "$url must use HTTPS." }
    $path = Join-Path $cache $sha256.ToLowerInvariant()
    if (-not (Test-Hash $path $sha256)) {
        & curl.exe --fail --silent --show-error --location --proto '=https' --proto-redir '=https' --retry 3 --output $path $url
        if ($LASTEXITCODE -ne 0) { throw "Download failed: $url" }
        if (-not (Test-Hash $path $sha256)) { Remove-Item -LiteralPath $path; throw "SHA-256 mismatch for $url." }
    }
    $path
}
function Assert-FileName($name) {
    if ($name -notmatch '^[A-Za-z0-9._-]+$' -or $name -match '^\.+$') { throw "Invalid file name '$name'." }
}

$archive = Get-Pinned $pin.archiveUrl $pin.archiveSha256
$staging = Join-Path $cache ([guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $staging | Out-Null
try {
    $hashes = [ordered]@{}
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::OpenRead($archive)
    try {
        foreach ($file in $files) {
            Assert-FileName $file.Name
            $entries = @($zip.Entries | Where-Object { $_.Name -eq $file.Name })
            if ($entries.Count -ne 1) { throw "Expected one $($file.Name) in the archive." }
            $target = Join-Path $staging $file.Name
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entries[0], $target)
            if (-not (Test-Hash $target $file.Value)) { throw "SHA-256 mismatch for $($file.Name)." }
            $hashes[$file.Name] = $file.Value
        }
    }
    finally { $zip.Dispose() }

    foreach ($notice in @($pin.extraNotices)) {
        if (-not $notice) { continue }
        Assert-FileName $notice.name
        Copy-Item -LiteralPath (Get-Pinned $notice.url $notice.sha256) -Destination (Join-Path $staging $notice.name)
        $hashes[$notice.name] = $notice.sha256
    }

    $ffmpeg = Join-Path $staging 'ffmpeg.exe'
    function Invoke-Ffmpeg([string]$Argument) {
        $output = & $ffmpeg -hide_banner $Argument
        if ($LASTEXITCODE -ne 0) { throw "ffmpeg $Argument failed." }
        $output
    }

    $version = (Invoke-Ffmpeg '-version') -join "`n"
    if (-not $version.Contains("ffmpeg version $($pin.version) ")) { throw "FFmpeg version is not $($pin.version)." }
    if ($version -notmatch 'configuration:') { throw 'FFmpeg did not report its build configuration.' }
    if ($version -match '--enable-(gpl|nonfree)\b') { throw "Build uses $($Matches[0])." }
    $licenseText = (Invoke-Ffmpeg '-L') -join "`n"
    if ($licenseText -notmatch 'Lesser General Public License') { throw 'FFmpeg does not report an LGPL license.' }

    $missing = @()
    foreach ($kind in $pin.required.PSObject.Properties) {
        $names = @{}
        foreach ($line in Invoke-Ffmpeg "-$($kind.Name)") {
            $parts = @($line.Trim() -split '\s+')
            $token = if ($kind.Name -eq 'protocols') { $parts[0] } elseif ($parts.Count -gt 1) { $parts[1] } else { '' }
            foreach ($name in $token -split ',') { $names[$name] = $true }
        }
        $missing += @($kind.Value | Where-Object { -not $names.ContainsKey($_) } | ForEach-Object { "$($kind.Name): $_" })
        if ($kind.Name -eq 'encoders') {
            foreach ($optional in $pin.optionalEncoders) { if (-not $names.ContainsKey($optional)) { Write-Warning "Optional encoder $optional is missing." } }
        }
    }
    if ($missing.Count) { throw "Build is missing: $($missing -join '; ')." }

    $noticePath = Join-Path $staging 'FFMPEG-NOTICE.txt'
    $noticeLines = @(
        "This software uses FFmpeg (https://ffmpeg.org), licensed under the $($pin.licenseName)."
        "FFmpeg is a separate program run by PulseCast. The binaries in this folder are unmodified."
        ""
        "Version: $($pin.version)"
        "Binary provider: $($pin.source)"
        "Binary download: $($pin.archiveUrl)"
        "FFmpeg source code: $($pin.sourceUrl)"
        "Build scripts and dependency versions: $($pin.buildScriptsUrl)"
        "License texts: $((@($hashes.Keys) | Where-Object { $_ -like '*.txt' }) -join ', ')"
        ""
        $licenseText
        $version
    )
    [IO.File]::WriteAllText($noticePath, ($noticeLines -join "`r`n"))
    $hashes['FFMPEG-NOTICE.txt'] = (Get-FileHash -LiteralPath $noticePath -Algorithm SHA256).Hash.ToLowerInvariant()

    $manifest = [ordered]@{ license = 'LGPL'; version = $pin.version; source = $pin.source; files = $hashes } | ConvertTo-Json
    [IO.File]::WriteAllText((Join-Path $staging 'ffmpeg-bundle.json'), $manifest)
    Move-Item -LiteralPath $staging -Destination $OutputDirectory
    Write-Host "Bundled FFmpeg $($pin.version) in $OutputDirectory"
}
finally { if (Test-Path -LiteralPath $staging) { Remove-Item -LiteralPath $staging -Recurse -Force } }
