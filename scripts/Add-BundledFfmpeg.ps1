<#
.SYNOPSIS
Packaging step. Fetches the FFmpeg build and its source archive pinned in scripts/ffmpeg-release.json,
verifies both, writes the app bundle to OutputDirectory, and copies the source archive to
SourceDirectory so it ships beside the installer. The app itself never downloads FFmpeg.
See docs/FFMPEG.md.
#>
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$SourceDirectory,
    [string]$Config = (Join-Path $PSScriptRoot 'ffmpeg-release.json')
)
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$pin = Get-Content -Raw $Config | ConvertFrom-Json
$notices = Join-Path $root 'src\PulseCast.Core\Licenses'
$components = Get-Content -Raw (Join-Path $notices 'ffmpeg-components.json') | ConvertFrom-Json
foreach ($key in 'binaryUrl', 'binarySha256', 'sourceUrl', 'sourceSha256') {
    if (-not $pin.$key) { throw "$Config has no $key. Pin a stored FFmpeg build and its source archive first (docs/FFMPEG.md)." }
}
if ($pin.build -ne $components.build) { throw "Pinned build $($pin.build) does not match the notices for $($components.build)." }
if (Test-Path -LiteralPath $OutputDirectory) { throw "$OutputDirectory already exists." }

$cache = Join-Path $root '.work\ffmpeg-cache'
New-Item -ItemType Directory -Force $cache | Out-Null

function Get-Sha256($path) { (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() }
function Test-Hash($path, $expected) {
    (Test-Path -LiteralPath $path -PathType Leaf) -and (Get-Sha256 $path) -eq $expected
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

$binary = Get-Pinned $pin.binaryUrl $pin.binarySha256
$source = Get-Pinned $pin.sourceUrl $pin.sourceSha256
$staging = Join-Path $cache ([guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory "$staging\bundle", "$staging\source" | Out-Null
try {
    # The source archive must hold every pinned input and the build script.
    $sourceName = "ffmpeg-$($pin.build)-sources"
    & tar.exe -xf $source -C "$staging\source"
    if ($LASTEXITCODE -ne 0) { throw 'Could not read the source archive.' }
    $sourceRoot = Join-Path "$staging\source" $sourceName
    foreach ($name in 'build-ffmpeg.sh', 'ffmpeg-components.json', 'BUILDINFO.txt') {
        if (-not (Test-Path -LiteralPath (Join-Path $sourceRoot $name))) { throw "Source archive lacks $name." }
    }
    foreach ($component in $components.components) {
        if (-not (Test-Hash (Join-Path $sourceRoot "inputs\$($component.file)") $component.sha256)) {
            throw "Source archive lacks the pinned $($component.file)."
        }
    }

    $bundle = "$staging\bundle"
    $expected = @('ffmpeg.exe', 'BUILDINFO.txt', 'toolchain-runtime.txt') + @($components.components | ForEach-Object { $_.notice })
    $hashes = [ordered]@{}
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::OpenRead($binary)
    try {
        if ($zip.Entries.Count -ne $expected.Count) { throw 'Unexpected file count in the FFmpeg archive.' }
        foreach ($name in $expected) {
            $entry = $zip.GetEntry($name)
            if (-not $entry) { throw "FFmpeg archive lacks $name." }
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, (Join-Path $bundle $name))
            $hashes[$name] = Get-Sha256 (Join-Path $bundle $name)
        }
    }
    finally { $zip.Dispose() }
    foreach ($component in $components.components) {
        $shipped = [IO.File]::ReadAllText((Join-Path $bundle $component.notice)).Replace("`r`n", "`n")
        $inApp = [IO.File]::ReadAllText((Join-Path $notices $component.notice)).Replace("`r`n", "`n")
        if ($shipped -cne $inApp) { throw "$($component.notice) differs from the notice shown in the app." }
    }

    $ffmpeg = Join-Path $bundle 'ffmpeg.exe'
    function Invoke-Ffmpeg([string]$Argument) {
        $output = & $ffmpeg -hide_banner $Argument
        if ($LASTEXITCODE -ne 0) { throw "ffmpeg $Argument failed." }
        $output
    }

    $version = (Invoke-Ffmpeg '-version') -join "`n"
    if (-not $version.Contains("ffmpeg version $($pin.build) ")) { throw "FFmpeg version is not $($pin.build)." }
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
    }
    if ($missing.Count) { throw "Build is missing: $($missing -join '; ')." }

    $noticePath = Join-Path $bundle 'FFMPEG-NOTICE.txt'
    $noticeLines = @(
        'This software uses libraries from the FFmpeg project (https://ffmpeg.org) under the LGPLv3.'
        'This software is based in part on the work of the Independent JPEG Group.'
        'FFmpeg is a separate program run by PulseCast.'
        ''
        "Build: $($pin.build)"
        "Source code and build script: $($pin.sourceUrl)"
        "Source archive SHA-256: $($pin.sourceSha256)"
        ''
        'Components:'
        ($components.components | ForEach-Object { "  $($_.name) $($_.version) ($($_.license)): $($_.notice)" })
        '  Compiler runtime libraries: toolchain-runtime.txt'
        ''
        $licenseText
        $version
    )
    [IO.File]::WriteAllText($noticePath, ($noticeLines -join "`r`n"))
    $hashes['FFMPEG-NOTICE.txt'] = Get-Sha256 $noticePath

    $manifest = [ordered]@{ license = 'LGPL'; version = $pin.build; sourceUrl = $pin.sourceUrl; files = $hashes } | ConvertTo-Json
    [IO.File]::WriteAllText((Join-Path $bundle 'ffmpeg-bundle.json'), $manifest)

    New-Item -ItemType Directory -Force $SourceDirectory | Out-Null
    Copy-Item -LiteralPath $source -Destination (Join-Path $SourceDirectory "$sourceName.tar")
    Move-Item -LiteralPath $bundle -Destination $OutputDirectory
    Write-Host "Bundled FFmpeg $($pin.build) in $OutputDirectory"
}
finally { if (Test-Path -LiteralPath $staging) { Remove-Item -LiteralPath $staging -Recurse -Force } }
