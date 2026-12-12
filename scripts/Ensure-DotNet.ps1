# Provision only inside this checkout. No machine install or persistent PATH changes.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$manifest = Get-Content -Raw (Join-Path $PSScriptRoot 'dotnet-sdk.json') | ConvertFrom-Json
$pin = Get-Content -Raw (Join-Path $root 'global.json') | ConvertFrom-Json
if ($pin.sdk.version -ne $manifest.version) { throw 'SDK pin and manifest differ' }
if ($manifest.sha512 -notmatch '^[0-9a-fA-F]{128}$') { throw 'Invalid SDK checksum' }
$uri = [Uri]$manifest.url
if ($uri.Scheme -ne 'https' -or $uri.Host -ne 'builds.dotnet.microsoft.com') { throw 'Unapproved SDK source' }

$tools = Join-Path $root '.work/tools'
$install = Join-Path $tools "dotnet-$($manifest.version)"
$dotnet = Join-Path $install 'dotnet.exe'
if (-not (Test-Path $dotnet)) {
    New-Item -ItemType Directory -Force $tools | Out-Null
    $zip = Join-Path $tools "dotnet-sdk-$($manifest.version)-win-x64.zip"
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    Invoke-WebRequest -UseBasicParsing -Uri $uri -OutFile $zip -TimeoutSec 300
    if ((Get-FileHash $zip -Algorithm SHA512).Hash -ne $manifest.sha512) {
        throw 'SDK checksum mismatch: archive will not be extracted'
    }
    Expand-Archive -LiteralPath $zip -DestinationPath $install -Force
}
$env:DOTNET_ROOT = $install
$env:PATH = "$install;$env:PATH"
$env:DOTNET_CLI_HOME = Join-Path $root '.work/dotnet-home'
$env:NUGET_PACKAGES = Join-Path $root '.work/nuget-packages'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
Push-Location $root
try {
    $actual = & $dotnet --version
    if ($LASTEXITCODE -ne 0 -or $actual.Trim() -ne $manifest.version) { throw 'Pinned SDK verification failed' }
    Write-Host "Using verified SDK $actual from this workspace"
} finally { Pop-Location }
