<#
.SYNOPSIS
Installs, launches, and uninstalls PulseCast for the current user. Meant for clean CI runners.
Refuses to run if PulseCast is already installed or has user data.
#>
param(
    [Parameter(Mandatory)][string]$Setup,
    # Optional folder holding a newer build's releases. When set, the app updates itself to it.
    [string]$UpdateFeed,
    # The app inside -Setup. Updates read the name from each package, so it may differ.
    [string]$ExeName = 'PulseCast.Studio.exe',
    [string]$UpdatedExeName = 'PulseCast.Studio.exe',
    [switch]$WithoutFfmpeg
)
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

$telemetry = Join-Path $env:LOCALAPPDATA 'PulseCast\telemetry'
$updates = Join-Path $env:LOCALAPPDATA 'PulseCast\updates'
$stateFiles = @('updates.log', 'update-attempt.txt', 'update-verified.txt', 'startup-attempts.txt' | ForEach-Object { Join-Path $telemetry $_ }) + $updates
foreach ($path in $stateFiles) { if (Test-Path $path) { throw "$path already exists. Run this test on a clean user profile." } }
if ($UpdateFeed) {
    $UpdateFeed = (Resolve-Path $UpdateFeed).Path
}

$previousBackend = $env:PULSECAST_CAMERA_BACKEND
$env:PULSECAST_CAMERA_BACKEND = 'sim'
$app = $null
try {
    Invoke-Checked $Setup '--silent'
    $exe = Join-Path $installRoot "current\$ExeName"
    $process = [IO.Path]::GetFileNameWithoutExtension($ExeName)
    foreach ($path in $exe, $shortcut, $uninstallKey) {
        if (-not (Test-Path $path)) { throw "Install did not create $path." }
    }
    if (Test-Path $data) { throw 'An installer hook started the app and created user data.' }
    Write-Host 'PASS install'

    if (-not $WithoutFfmpeg) {
        $bundle = Join-Path $installRoot 'current\ffmpeg'
        $manifest = Get-Content -Raw (Join-Path $bundle 'ffmpeg-bundle.json') | ConvertFrom-Json
        foreach ($name in 'ffmpeg.exe', 'ffmpeg.txt', 'FFMPEG-NOTICE.txt') {
            if (-not $manifest.files.$name) { throw "FFmpeg bundle manifest lacks $name." }
        }
        foreach ($file in $manifest.files.PSObject.Properties) {
            if ((Get-FileHash -LiteralPath (Join-Path $bundle $file.Name) -Algorithm SHA256).Hash -ne $file.Value) { throw "Bundled $($file.Name) does not match its hash." }
        }
        if (-not (Test-Path (Join-Path (Split-Path -Parent $Setup) "ffmpeg-$($manifest.version)-sources.tar"))) { throw 'The FFmpeg source archive is missing beside the installer.' }
        Write-Host 'PASS bundled FFmpeg'
    }

    $app = Start-Process $exe -PassThru
    Wait-Until { Test-Path $data } 'the user data folder'
    Wait-Until { $app.Refresh(); $app.HasExited -or $app.MainWindowHandle -ne 0 } 'the app window'
    Start-Sleep -Seconds 3
    $app.Refresh()
    if ($app.HasExited) { throw "The app exited with $($app.ExitCode)." }
    Write-Host 'PASS launch'

    $app.Kill()
    $app.WaitForExit()
    if ($UpdateFeed) {
        Add-Type -AssemblyName System.Security
        $config = Join-Path $data 'pulsecast.json'
        $keyFile = Join-Path $data 'pulsecast.streamkey.dpapi'
        $dummy = 'update-test-dummy-key'
        Set-Content $config '{"FirstRunCompleted":true,"SaveKeyForReuse":true,"BitrateKbps":4321}' -Encoding ascii
        [IO.File]::WriteAllBytes($keyFile, [Security.Cryptography.ProtectedData]::Protect([Text.Encoding]::UTF8.GetBytes($dummy), $null, 'CurrentUser'))
        $layouts = Join-Path $data 'pulsecast-layouts.json'
        Set-Content $layouts '{"Version":1,"Layout":"Screen","Layers":[{"Kind":"Text","Text":"update test"}]}' -Encoding ascii
        $before = (Get-FileHash $config).Hash, (Get-FileHash $keyFile).Hash, (Get-FileHash $layouts).Hash -join ','
        $marker = Join-Path $installRoot 'current\pulsecast.installed'
        $oldVersion = (Get-Content $marker -Raw).Trim()

        $env:PULSECAST_TEST_UPDATE_FEED = $UpdateFeed
        $app = Start-Process $exe -PassThru
        Wait-Until { Test-Path (Join-Path $telemetry 'update-verified.txt') } 'the update download' 120
        Wait-Until { $app.Refresh(); $app.MainWindowHandle -ne 0 } 'the app window'
        if ((Get-Content $marker -Raw).Trim() -ne $oldVersion) { throw 'The update was applied while the app was open.' }
        [void]$app.CloseMainWindow()
        if (-not $app.WaitForExit(60000)) { throw 'The app did not close.' }
        Wait-Until { try { (Get-Content $marker -Raw).Trim() -ne $oldVersion } catch { $false } } 'the update to apply' 120
        Wait-Until { -not (Get-Process Update -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$installRoot*" }) } 'the updater to finish'
        $updatedExe = Join-Path $installRoot "current\$UpdatedExeName"
        if (-not (Test-Path $updatedExe)) { throw "The update did not install $UpdatedExeName." }
        Write-Host "PASS update $oldVersion -> $((Get-Content $marker -Raw).Trim())"

        $app = Start-Process $updatedExe -PassThru
        Wait-Until { $app.Refresh(); $app.HasExited -or $app.MainWindowHandle -ne 0 } 'the updated app window'
        Start-Sleep -Seconds 3
        $app.Refresh()
        if ($app.HasExited) { throw "The updated app exited with $($app.ExitCode)." }
        [void]$app.CloseMainWindow()
        if (-not $app.WaitForExit(60000)) { throw 'The updated app did not close.' }
        $after = (Get-FileHash $config).Hash, (Get-FileHash $keyFile).Hash, (Get-FileHash $layouts).Hash -join ','
        if ($before -ne $after) { throw 'Settings, the saved key, or the saved layout changed during the update.' }
        $plain = [Text.Encoding]::UTF8.GetString([Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($keyFile), $null, 'CurrentUser'))
        if ($plain -ne $dummy) { throw 'The saved key could not be read after the update.' }
        Write-Host 'PASS settings and saved key survive the update'

        $newVersion = (Get-Content $marker -Raw).Trim()
        Set-Content $config '{"FirstRunCompleted":true,"SaveKeyForReuse":true,"BitrateKbps":2345}' -Encoding ascii
        Set-Content $layouts '{"Version":1,"Layout":"Screen","Layers":[{"Kind":"Text","Text":"changed"}]}' -Encoding ascii
        Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
        function Invoke-Button($window, [string[]]$labels) {
            $root = [Windows.Automation.AutomationElement]::FromHandle($window)
            foreach ($label in $labels) {
                $name = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty, $label)
                $button = $root.FindFirst([Windows.Automation.TreeScope]::Descendants, $name)
                if (-not $button -or $button.Current.IsOffscreen) { continue }
                $button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
                return $true
            }
            return $false
        }
        # Older builds roll back in one click. Newer ones ask to confirm.
        function Invoke-Rollback($window) {
            if (Invoke-Button $window @('Go back to the previous version', 'Go back')) { return $true }
            if (-not (Invoke-Button $window @('Restore previous version'))) { return $false }
            Wait-Until { Invoke-Button $window @('Restore and restart') } 'the rollback confirmation' 20
            return $true
        }
        $app = Start-Process $updatedExe -PassThru
        Wait-Until { $app.Refresh(); $app.MainWindowHandle -ne 0 } 'the updated app window'
        Wait-Until { $app.Refresh(); Invoke-Rollback $app.MainWindowHandle } 'the rollback button' 20
        if (-not $app.WaitForExit(60000)) { throw 'The app did not close for rollback.' }
        Wait-Until { try { (Get-Content $marker -Raw).Trim() -eq $oldVersion } catch { $false } } 'the rollback to apply' 120
        Wait-Until { Get-Process $process -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 } } 'the relaunched app'
        $app = Get-Process $process | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
        $restored = (Get-FileHash $config).Hash, (Get-FileHash $keyFile).Hash, (Get-FileHash $layouts).Hash -join ','
        if ($before -ne $restored) { throw 'Rollback did not restore the settings.' }
        if ((Get-Content (Join-Path $updates 'skipped-version.txt') -Raw).Trim() -ne $newVersion) { throw 'Rollback did not mark the update as skipped.' }
        Start-Sleep -Seconds 3
        [void]$app.CloseMainWindow()
        if (-not $app.WaitForExit(60000)) { throw 'The rolled-back app did not close.' }
        Start-Sleep -Seconds 3
        if ((Get-Content $marker -Raw).Trim() -ne $oldVersion) { throw 'The skipped update was applied again.' }
        Write-Host "PASS rollback $newVersion -> $oldVersion with settings restored"
    }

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
    Get-Process ([IO.Path]::GetFileNameWithoutExtension($ExeName)), ([IO.Path]::GetFileNameWithoutExtension($UpdatedExeName)) -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$installRoot\*" -or $_.Path -like "$updates\*" } | ForEach-Object { $_.Kill(); $_.WaitForExit() }
    $env:PULSECAST_CAMERA_BACKEND = $previousBackend
    if ($UpdateFeed) {
        $env:PULSECAST_TEST_UPDATE_FEED = $null
        $log = Join-Path $telemetry 'updates.log'
        if (Test-Path $log) { Get-Content $log | Write-Host }
    }
    $stateFiles | Where-Object { Test-Path $_ } | Remove-Item -Recurse -Force
    if (Test-Path $data) { Remove-Item $data -Recurse -Force }
}
