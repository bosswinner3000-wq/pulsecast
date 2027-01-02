<#
.SYNOPSIS
Builds the unsigned, self-contained PulseCast installer with Velopack.
Output goes to artifacts/installer. Nothing is uploaded or published.
#>
param(
    [string]$Version,
    [string]$OutputDirectory,
    # Test builds only. Leaves FFmpeg out, so the result is not a release candidate.
    [switch]$WithoutFfmpeg
)
$ErrorActionPreference = 'Stop'

# Keep in step with the Velopack package in PulseCast.App.csproj and PulseCast.Core.csproj.
$velopackVersion = '1.2.161'
# Velopack installs to %LOCALAPPDATA%\<packId>. User data lives in %LOCALAPPDATA%\PulseCast,
# so this ID must differ or an uninstall would delete it.
$packId = 'PulseCastApp'

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src\PulseCast.App\PulseCast.App.csproj'
if (-not $Version) { $Version = ([xml](Get-Content -Raw $project)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1 }
if ($Version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$') { throw "Version '$Version' must look like 1.2.3 or 1.2.3-beta.1." }
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $root 'artifacts\installer' }
$OutputDirectory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)

$publish = Join-Path $OutputDirectory 'publish'
$releases = Join-Path $OutputDirectory 'releases'
foreach ($dir in $publish, $releases) {
    if (Test-Path $dir) { throw "$dir already exists. Choose a new -OutputDirectory." }
}

$toolDir = Join-Path $root ".work\vpk-$velopackVersion"
$vpk = Join-Path $toolDir 'vpk.exe'
if (-not (Test-Path $vpk)) {
    dotnet tool install vpk --version $velopackVersion --tool-path $toolDir
    if ($LASTEXITCODE -ne 0) { throw 'Installing vpk failed.' }
}

Push-Location $root
try {
    dotnet publish $project -c Release -r win-x64 --self-contained true "-p:Version=$Version" -o $publish
    if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }

    if ($WithoutFfmpeg) {
        Write-Warning 'Building a test installer without FFmpeg.'
    }
    else {
        # Inside the package, so updates replace FFmpeg with the app. The source archive
        # lands beside the installer and must be published with it.
        & (Join-Path $PSScriptRoot 'Add-BundledFfmpeg.ps1') -OutputDirectory (Join-Path $publish 'ffmpeg') -SourceDirectory $releases
    }

    # Tells AppDataPaths to keep settings outside the install folder.
    Set-Content -Path (Join-Path $publish 'pulsecast.installed') -Value $Version -Encoding ascii

    & $vpk pack --packId $packId --packVersion $Version --packDir $publish --mainExe PulseCast.App.exe `
        --packTitle PulseCast --packAuthors PulseCast --runtime win-x64 --shortcuts StartMenuRoot `
        --icon (Join-Path $root 'assets\brand\pulsecast.ico') --noPortable --outputDir $releases
    if ($LASTEXITCODE -ne 0) { throw 'vpk pack failed.' }
}
finally { Pop-Location }

$setup = Get-ChildItem $releases -Filter '*Setup.exe' | Select-Object -First 1
if (-not $setup) { throw 'vpk did not produce an installer.' }
$sums = Get-ChildItem $releases -File | Where-Object { $_.Extension -in '.exe', '.nupkg', '.tar' } | ForEach-Object {
    '{0}  {1}' -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant(), $_.Name
}
Set-Content -Path (Join-Path $releases 'SHA256SUMS.txt') -Value $sums -Encoding ascii
Write-Host "Installer: $($setup.FullName)"
