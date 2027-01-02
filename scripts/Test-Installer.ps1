<#
.SYNOPSIS
Installs, launches, and uninstalls PulseCast for the current user. Meant for clean CI runners.
Refuses to run if PulseCast is already installed or has user data.
#>
param([Parameter(Mandatory)][string]$Setup)
$ErrorActionPreference = 'Stop'

$Setup = (Resolve-Path $Setup).Path
$installRoot = Join-Path $env:LOCALAPPDATA 'PulseCastApp'
$data = Join-Path $env:LOCALAPPDATA 'PulseCast\data'
$shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'PulseCast.lnk'
$uninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\PulseCastApp'
foreach ($path in $installRoot, $data, $shortcut, $uninstallKey) {
    if (Test-Path $path) { throw "$path already exists. Run this test on a clean user profile." }
}

function Invoke-Checked($file, $arguments) {
    $process = Start-Process $file -ArgumentList $arguments -PassThru
    if (-not $process.WaitForExit(120000)) { throw "$file timed out." }
    if ($process.ExitCode -ne 0) { throw "$file exited with $($process.ExitCode)." }
}

function Wait-Until([scriptblock]$condition, $what, $seconds = 60) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while (-not (& $condition)) {
        if ((Get-Date) -gt $deadline) { throw "Timed out waiting for $what." }
        Start-Sleep -Milliseconds 500
    }
}

$previousBackend = $env:PULSECAST_CAMERA_BACKEND
$env:PULSECAST_CAMERA_BACKEND = 'sim'
$app = $null
try {
    Invoke-Checked $Setup '--silent'
    $exe = Join-Path $installRoot 'current\PulseCast.App.exe'
    foreach ($path in $exe, $shortcut, $uninstallKey) {
        if (-not (Test-Path $path)) { throw "Install did not create $path." }
    }
    if (Test-Path $data) { throw 'An installer hook started the app and created user data.' }
    Write-Host 'PASS install'

    $bundle = Join-Path $installRoot 'current\ffmpeg'
    $manifest = Get-Content -Raw (Join-Path $bundle 'ffmpeg-bundle.json') | ConvertFrom-Json
    foreach ($name in 'ffmpeg.exe', 'LICENSE.txt', 'FFMPEG-NOTICE.txt') {
        if (-not $manifest.files.$name) { throw "FFmpeg bundle manifest lacks $name." }
    }
    foreach ($file in $manifest.files.PSObject.Properties) {
        if ((Get-FileHash -LiteralPath (Join-Path $bundle $file.Name) -Algorithm SHA256).Hash -ne $file.Value) { throw "Bundled $($file.Name) does not match its hash." }
    }
    Write-Host 'PASS bundled FFmpeg'

    $app = Start-Process $exe -PassThru
    Wait-Until { Test-Path $data } 'the user data folder'
    Wait-Until { $app.Refresh(); $app.HasExited -or $app.MainWindowHandle -ne 0 } 'the app window'
    Start-Sleep -Seconds 3
    $app.Refresh()
    if ($app.HasExited) { throw "The app exited with $($app.ExitCode)." }
    Write-Host 'PASS launch'

    $app.Kill()
    $app.WaitForExit()
    $sentinel = Join-Path $data 'sentinel.txt'
    Set-Content $sentinel 'keep'

    Invoke-Checked (Join-Path $installRoot 'Update.exe') '--uninstall --silent'
    Wait-Until { -not (Test-Path $exe) -and -not (Test-Path $uninstallKey) } 'uninstall'
    if (Test-Path $shortcut) { throw 'Uninstall left the Start menu shortcut.' }
    if (-not (Test-Path $sentinel)) { throw 'Uninstall removed user data.' }
    Write-Host 'PASS uninstall'
}
finally {
    if ($app -and -not $app.HasExited) { $app.Kill(); $app.WaitForExit() }
    $env:PULSECAST_CAMERA_BACKEND = $previousBackend
    if (Test-Path $data) { Remove-Item $data -Recurse -Force }
}
