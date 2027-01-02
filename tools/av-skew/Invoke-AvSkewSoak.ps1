#Requires -Version 7
<#
.SYNOPSIS
  Operator helper for the 60-minute A/V sync soak using Flash+Beep + Analyzer.

.DESCRIPTION
  Does NOT start PulseCast or the picker. Builds tools, prints the exact run order,
  and optionally analyzes an existing receiver recording.

  Targets (#5): |skew| ≤ 50 ms after ≤ 5 s settle; |Δskew initial→final| ≤ 33 ms (one frame @ 30 fps).
#>
param(
    [string]$Recording,
    [string]$OutReport = ".\av-sync-60min-report.json",
    [string]$Ffmpeg,
    [double]$DurationSec = 3600,
    [double]$IntervalSec = 60,
    [switch]$BuildOnly,
    [switch]$AnalyzeOnly
)

$ErrorActionPreference = "Stop"
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
if (-not (Test-Path (Join-Path $root "src\PulseCast.Studio\PulseCast.Studio.csproj"))) {
    $root = "C:\PulseCast"
}

function Assert-NativeExit([string]$Step) {
    if ($null -eq $LASTEXITCODE -or $LASTEXITCODE -ne 0) {
        throw "$Step failed with exit code $LASTEXITCODE"
    }
}

Write-Host "Repo root: $root"
dotnet build (Join-Path $root "tools\av-skew\PulseCast.AvSkew.FlashBeep\PulseCast.AvSkew.FlashBeep.csproj") -c Release
Assert-NativeExit "FlashBeep build"
dotnet build (Join-Path $root "tools\av-skew\PulseCast.AvSkew.Analyzer\PulseCast.AvSkew.Analyzer.csproj") -c Release
Assert-NativeExit "Analyzer build"
dotnet test (Join-Path $root "tests\PulseCast.AvSkew.Tests\PulseCast.AvSkew.Tests.csproj") -c Release
Assert-NativeExit "AvSkew tests"

if ($BuildOnly) {
    Write-Host "BuildOnly complete."
    exit 0
}

$flashBeep = Join-Path $root "tools\av-skew\PulseCast.AvSkew.FlashBeep\bin\Release\net10.0-windows\PulseCast.AvSkew.FlashBeep.exe"
$analyzer = Join-Path $root "tools\av-skew\PulseCast.AvSkew.Analyzer\bin\Release\net10.0\PulseCast.AvSkew.Analyzer.exe"

if (-not $AnalyzeOnly) {
    Write-Host @"

=== 60-min soak run order (manual PulseCast + receiver) ===
1. Start private RTMP receiver (e.g. MediaMTX).
2. Start Flash+Beep (captures as WGC source; speakers → loopback):
     & '$flashBeep' --interval-sec $IntervalSec --duration-sec $DurationSec --events .\.evidence\m13\flash-beep-events.jsonl
3. In PulseCast: Input kind = Windows Capture (WGC) → Pick Flash+Beep window (or its display) → Start with mic+loopback defaults.
4. Record/remux receiver for the full duration to a file (mp4/mkv/flv).
5. Stop PulseCast / Flash+Beep when duration elapses.
6. Analyze:
     & '$analyzer' analyze --input <recording> --out $OutReport

"@
}

if ($Recording) {
    $ffArgs = @("analyze", "--input", $Recording, "--out", $OutReport, "--mode", "av-sync-60min")
    if ($Ffmpeg) { $ffArgs += @("--ffmpeg", $Ffmpeg) }
    & $analyzer @ffArgs
    exit $LASTEXITCODE
}
