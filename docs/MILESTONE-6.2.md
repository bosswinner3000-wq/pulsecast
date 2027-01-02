# Milestone 6.2: Update safety and plugin compatibility

Status: update safety is implemented in `PulseCast.Core`. The extension API comes in a later PR.

## Staged updates
- After the SHA-256 check, `StagedUpdateCheck` unpacks the new version into `%LOCALAPPDATA%\PulseCast\updates\staging` and starts it with `--pulsecast-update-check <settings copy>`.
- The new version reads a copy of the user's settings and exits with 0. This argument and exit code are a fixed contract that every later host, including the WPF app, must keep.
- Only an update that passes is offered. Hovering over the status line lists the checks passed. The unpacked copy is deleted, and Velopack installs from the same verified package.
- If the installed version cannot read the settings either, the check uses empty settings so updates are not blocked. A refused version is skipped until a newer one appears. A check that times out or cannot run is retried on the next launch.
- Updates and rollback still wait while streaming, recording, or reconnecting. Closing during reconnect backoff now defers the update too.

## Rollback
- Before an update applies, `UpdateRollbackStore` keeps the installed package and a copy of every `*.json` file in the data folder, including `pulsecast.json` and `pulsecast-layouts.json`.
- The **Go back** button appears only when there is something to go back to. One click reinstalls the previous version and relaunches it. That version restores the settings before reading them, so a failed downgrade changes nothing. If restoring fails, that launch runs in Safe Mode and the next launch tries again.
- The version left behind is skipped until a newer one appears.
- The previous version is kept until a clean session: the stream reached Running on every lane, never failed or reconnected, and the user stopped it. If another update arrives first, the way back to the last proven version is kept.
- Saved-key ciphertext is never copied or changed. A key saved or forgotten after the update stays that way. If the current settings are missing, empty, or unreadable, every saved key is kept.
- If `pulsecast.json` or `pulsecast-layouts.json` did not exist before the update, rollback removes it. Other settings files created after the update are left in place.

## Safe Mode
- Available in installed builds. Starts after two launches in a row that end within 10 seconds without closing normally, or when Shift is held while opening PulseCast.
- Extensions and cameras, including the Wi-Fi phone camera, are off. The second output, replay, virtual camera, and studio mode start off and the encoder starts on Auto; the user can turn those extras back on for that launch. No update is downloaded or applied. Rollback stays available.
- Saved layouts are not loaded, and their file is left untouched. Settings and saved keys are read but not written. The next normal launch uses them again.

## Compatibility policy
Enforced by `CompatibilityPolicy`.

1. Every extension declares the oldest and newest PulseCast version it supports (`major.minor.patch`, both included). Prerelease labels are ignored.
2. PulseCast does not load an extension outside that range, or one with a missing or invalid range, and says why in one plain sentence.
3. Safe Mode loads no extensions.
4. Settings files may carry a `SettingsVersion` number. A missing number means 1. Adding optional fields keeps the number. A change that older builds would misread raises it.
5. A build treats a newer `SettingsVersion` as unreadable: it uses defaults and keeps saved keys, under the same rules as any unreadable settings file. A staged update that cannot read settings the installed version can read is refused.
   Saved layouts carry their own `Version` number, and a newer one is kept without being loaded or overwritten.
6. Rollback restores settings saved by the older version, so a build only has to read its own format and older ones.
