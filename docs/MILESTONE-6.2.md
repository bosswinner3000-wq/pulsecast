# Milestone 6.2: Update safety and plugin compatibility

Status: update safety and a small extension API are implemented in `PulseCast.Core`.

## Staged updates
- After the SHA-256 check, `StagedUpdateCheck` unpacks the new version into `%LOCALAPPDATA%\PulseCast\updates\staging` and starts it with `--pulsecast-update-check <settings copy>`.
- The new version reads a copy of the user's settings and exits with 0. This argument and exit code are a fixed contract that every later host, including the WPF app, must keep.
- Only an update that passes is offered. Hovering over the status line lists the checks passed. The unpacked copy is deleted, and Velopack installs from the same verified package.
- If the installed version cannot read the settings either, the check uses empty settings so updates are not blocked. A refused version (exit code 3, or a package with the wrong contents) is skipped until a newer one appears. Any other exit code is retried on the next launch, and the third such failure of the same version counts as a refusal. A check that times out or cannot run is retried on the next launch.
- Updates and rollback still wait while streaming, recording, or reconnecting. Closing during reconnect backoff now defers the update too.

## Rollback
- Before an update applies, `UpdateRollbackStore` keeps the installed package and a copy of every `*.json` file in the data folder, including `pulsecast.json` and `pulsecast-layouts.json`.
- The **Restore previous version** button appears only when there is something to go back to. Confirming it reinstalls the previous version and relaunches it. That version restores the settings before reading them, so a failed downgrade changes nothing. If restoring fails, that launch runs in Safe Mode and the next launch tries again.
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

## Extension API
Lives in `src/PulseCast.Core/Extensions`.

- `ExtensionHost` loads first-party extensions listed in `BuiltInExtensions`. An extension is a video source (`IExtensionSource`), a video filter (`IExtensionFilter`), or a video output (`IExtensionOutput`).
- Loading goes through `CompatibilityPolicy.CheckExtension` with `SafeMode.IsActive`. A refused extension is never created, and the reason is kept in `Problems`.
- One built-in extension ships: a **Black and white** filter. Built-in extensions are compiled into Core, so each declares the `major.minor` release line it was built with.
- An extension that throws is turned off on its own. The message leaves out the error text.

### Privacy and security
- The host follows the privacy cover of `StreamService.Preview`. While everything is hidden, extensions get and give no frames, and each is told to drop what it holds. A frame that was in progress across a hide is discarded.
- Hiding never waits for an extension. If one is mid-call, it is cleared as soon as that call returns.
- Outputs are off until turned on.
- The contracts pass only pixels. Extensions get no settings, stream keys, commands, or access to Remote and phone pairing, and the API opens no network listener.
- The API is internal and loads nothing from disk. It is not a sandbox: first-party extensions are trusted code and must not block or open listeners of their own.
- PulseCast does not run OBS plugins.

### Limits
- The stream pipeline and the app windows don't call the host yet, so users can't pick an extension. There is no extension manager.
- Video only. There are no audio extensions.
