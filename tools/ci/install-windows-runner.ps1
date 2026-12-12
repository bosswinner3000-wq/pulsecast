#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Install and register a GitLab shell runner on this Windows host for PulseCast.

.DESCRIPTION
  Downloads gitlab-runner-windows-amd64.exe to C:\GitLab-Runner, prompts for a
  project runner authentication token (secure prompt only — never a CLI arg),
  registers non-interactively against https://gitlab.com with executor shell
  and shell pwsh/powershell (name only; tags / untagged / locked are set in
  GitLab UI when creating the runner), then installs/starts the Windows
  service and prints `gitlab-runner verify` output.

  Run elevated on the Dell Latitude after creating a project runner in GitLab UI
  (tag pulsecast-windows, Run untagged jobs = OFF).

.NOTES
  Do not pass the token on the command line. Do not echo or log the token.
#>

[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$RunnerDir = 'C:\GitLab-Runner'
$RunnerExe = Join-Path $RunnerDir 'gitlab-runner.exe'
# Pin + checksum (release.sha256 for v19.3.0). Do not use /latest/.
$RunnerVersion = 'v19.3.0'
$RunnerUrl = "https://gitlab-runner-downloads.s3.amazonaws.com/$RunnerVersion/binaries/gitlab-runner-windows-amd64.exe"
$RunnerSha256 = 'bc4ac4eb1b566020888867c183d2d510efe3878b394e7b914de67f2302482984'
$GitLabUrl = 'https://gitlab.com/'
$RunnerTag = 'pulsecast-windows'
$RunnerDescription = 'pulsecast-dell-windows'

function Test-IsAdministrator {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($identity)
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Write-PrerequisiteChecklist {
    Write-Host ''
    Write-Host '=== Prerequisites this script does NOT install ==='
    Write-Host '  [ ] Git for Windows on PATH (required for job checkout)'
    Write-Host '  [ ] PowerShell 5.1+ (Windows PowerShell) or pwsh — shell executor'
    Write-Host '  [ ] Outbound HTTPS to gitlab.com and builds.dotnet.microsoft.com'
    Write-Host '  [ ] Disk space for clone + .work/tools (.NET SDK 10.0.404 zip cache)'
    Write-Host '  [ ] Project runner token created in GitLab (tag pulsecast-windows,'
    Write-Host '      Run untagged jobs = OFF). Paste only at the secure prompt below.'
    Write-Host ''
    Write-Host 'Not required for current windows-x64-build job:'
    Write-Host '  - Preinstalled .NET SDK (job uses scripts/Ensure-DotNet.ps1 pin 10.0.404)'
    Write-Host '  - Visual Studio / VS Build Tools'
    Write-Host '  - Windows SDK (standalone)'
    Write-Host '  - Rust / cargo'
    Write-Host ''
}

if (-not (Test-IsAdministrator)) {
    throw 'Run this script elevated (Run as administrator).'
}

Write-PrerequisiteChecklist

if (-not (Test-Path -LiteralPath $RunnerDir)) {
    New-Item -ItemType Directory -Path $RunnerDir -Force | Out-Null
}

Write-Host "Downloading GitLab Runner $RunnerVersion to $RunnerExe ..."
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
Invoke-WebRequest -UseBasicParsing -Uri $RunnerUrl -OutFile $RunnerExe -TimeoutSec 300
if (-not (Test-Path -LiteralPath $RunnerExe) -or (Get-Item -LiteralPath $RunnerExe).Length -lt 1MB) {
    throw "Download failed or runner binary too small: $RunnerExe"
}
$actualSha = (Get-FileHash -LiteralPath $RunnerExe -Algorithm SHA256).Hash.ToLowerInvariant()
if ($actualSha -ne $RunnerSha256) {
    Remove-Item -LiteralPath $RunnerExe -Force -ErrorAction SilentlyContinue
    throw "Runner SHA-256 mismatch for $RunnerVersion. Expected $RunnerSha256, got $actualSha"
}
Write-Host "SHA-256 verified: $actualSha"

Write-Host 'Enter the GitLab project runner authentication token (input hidden).'
$secureToken = Read-Host -AsSecureString -Prompt 'Runner auth token'
if ($null -eq $secureToken -or $secureToken.Length -eq 0) {
    throw 'Runner auth token is required.'
}

$bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secureToken)
try {
    $plainToken = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr)
} finally {
    [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr)
}

if ([string]::IsNullOrWhiteSpace($plainToken)) {
    throw 'Runner auth token is required.'
}

# Prefer pwsh when present; otherwise Windows PowerShell.
$shell = 'powershell'
if (Get-Command pwsh -ErrorAction SilentlyContinue) {
    $shell = 'pwsh'
}

Push-Location $RunnerDir
try {
    Write-Host "Registering runner (executor=shell, shell=$shell, name=$RunnerDescription)..."
    Write-Host "Tags/untagged/locked are server-owned for auth tokens — set tag '$RunnerTag' and Run untagged=OFF in GitLab UI."
    # Token is passed only to the child process argv for register; never Write-Host / logged here.
    # Do not pass --tag-list, --run-untagged, --locked, --access-level, --maximum-timeout,
    # --paused, or --maintenance-note with a runner authentication token.
    & $RunnerExe register `
        --non-interactive `
        --url $GitLabUrl `
        --token $plainToken `
        --name $RunnerDescription `
        --executor shell `
        --shell $shell
    if ($LASTEXITCODE -ne 0) {
        throw "gitlab-runner register failed with exit code $LASTEXITCODE"
    }
} finally {
    $plainToken = $null
    [GC]::Collect()
    Pop-Location
}

Write-Host 'Installing GitLab Runner Windows service...'
& $RunnerExe install
if ($LASTEXITCODE -ne 0) {
    # Already-installed service is acceptable on re-run.
    Write-Host "gitlab-runner install exited $LASTEXITCODE (continuing if already installed)."
}

Write-Host 'Starting GitLab Runner service...'
& $RunnerExe start
if ($LASTEXITCODE -ne 0) {
    throw "gitlab-runner start failed with exit code $LASTEXITCODE"
}

Write-Host ''
Write-Host '=== gitlab-runner verify ==='
& $RunnerExe verify
$verifyExit = $LASTEXITCODE
Write-Host "verify exit code: $verifyExit"
if ($verifyExit -ne 0) {
    throw "gitlab-runner verify failed with exit code $verifyExit"
}

Write-Host ''
Write-Host "Runner ready. Confirm Online under Project → Settings → CI/CD → Runners."
Write-Host "Jobs tagged '$RunnerTag' can now pick this host. Pending jobs until Online are expected."
Write-PrerequisiteChecklist
