# PulseCast progress

Source of truth for this GitHub workspace: `bosswinner3000-wq/pulsecast`.
Windows CI: `.github/workflows/windows-build.yml` with `PULSECAST_CAMERA_BACKEND=sim`.

## Current

| Milestone | Status |
| --- | --- |
| 1.1–5.5 | Merged on `main` (`ed89042b74816df664d22bb8d77317f91e1278d0`) |
| **5.5 stabilization follow-up (PR #20)** | **Merged** (`7b72347ed0a0719318580d0f971b3f3d1953792a`) |
| **Agent safety rules and planning docs (PR #21)** | **Merged** (`4aa9694a7be0566d974721d87044598af4f233c6`) |
| **5.5 leftover saved-key and remote fixes (PR #23)** | **Merged** (`e8896b5de16cecc165ffd89460c126f3acc9c41a`) |
| **Live camera capture (PR #22)** | **Merged** (`710ff5d862ddbfa226eca6e2c1210aa999b32570`) |
| **6.1 phase 1: user data location (PR #24)** | **Merged** (`dd109bcd395327bf74ebb7bf802f86224ba2aa67`) |
| **6.1 phase 2: installer (PR #25)** | **Merged** (`dce15d7c8541e9c66054e0b858a9cdfa43f5b70c`) |
| **Engine separation, slice 1: `PulseCast.Core` (PR #27)** | **Merged** (`912f11a07bdbef0775c2ba2c1e544e24769fd7a1`) |
| **Engine separation, slice 2: preferences and saved keys (PR #29)** | **Merged** (`ea7da3a1b9241d26c0ac5982f8bceb6cf11f618e`) |
| **Engine separation, slice 3: start/stop and health (PR #32)** | **Merged** (`b698574de58880cc2c2d5d129f3480738734f837`) |
| **Engine separation, slice 4: remote and hotkey commands (PR #35)** | **Merged** (`c607c8bf7e426d9d2ba2db1eb37ed6a396aac786`) |
| **Engine separation, slice 5: cameras and layouts (PR #46)** | **Merged** (`62bc7c63178636d0e3027ca9e02a3b1c0420f586`) |
| **Saved layouts and sources** | **Merged (#51, `f6e1acf`)** |
| **6.1 phase 3: quiet updates** | **In review on `cursor/quiet-updates-a6f9`** |

| **Engine separation, slice 5: cameras and layouts** | **In review on `cursor/core-cameras-layouts-8a28`** |
| **6.1 phase 3: quiet updates (PR #36)** | **Merged** (`3699045`) |
| **6.1 phase 5: local reports (PR #44)** | **In review on `cursor/local-reports-a6f9`** |

## Browser phone camera with local HTTPS

Colin approved local HTTPS on Jan 2, 2027. When no USB or Phone Link camera is listed, Use my phone starts an HTTPS listener on the PC's private network address and shows a QR code that pairs in one scan, with the address and pairing code as a fallback. The QR code is generated with QRCoder (MIT). The certificate is self-signed, created on the PC, reused across runs, and stored as DPAPI CurrentUser ciphertext. The user accepts the phone browser's certificate warning. The browser decides how long to remember that choice.

- The page sends JPEG frames over HTTPS, up to 15 fps at 720p or 1080p, with flip camera. Frames reach the Your phone layer through the normal camera pump. This replaces the WebRTC transport named in the roadmap.
- The pairing code keeps its 30-minute expiry and per-client lockout. It is exchanged for a random session token that expires after 30 idle minutes or 12 hours in total. One phone at a time. Read timeouts and the 16-connection cap match the remote, with at most 8 connections per device.
- After 5 seconds without frames both sides show Reconnecting, and the feed resumes without pairing again. Privacy off drops phone frames and turns off the phone camera; the user taps Start camera again after the next Go live. The PC enforces this even if the phone was offline at the time.
- Phone microphone audio (approved Jan 2, 2027): the page asks for the microphone separately after the camera starts and sends uncompressed audio over the same paired HTTPS connection. It has a Mute mic button, and refusing the microphone leaves video working. The PC mixes it while live on its own Phone microphone channel with volume and mute, which the WPF mixer shows while the phone connection is on. Audio and video share one timeline built from the phone's capture times; simulated tests with jitter and clock drift hold skew within 50 ms and drift within 33 ms. The shared timeline absorbs up to 400 ms of difference in network delay; beyond that, sound and picture can drift apart. Hide everything drops buffered audio and rejects audio from before it, as with frames. Desktop Edge on a cloud VM with simulated devices: **PASS** for audio reaching the mix, mute, flip, hiding, and video continuing after the microphone was refused. Real-phone microphone and measured sync on the Dell: **NOT RUN**.
- After 15 seconds without contact, including when the PC stops the connection, the page turns off the camera and microphone. Pairing a phone keeps the saved choice of an unrelated unplugged camera.
- Not built: network announcement and flipping the camera from the PC. PulseCast Remote stays on HTTP with its own code.

Desktop Edge on a cloud VM with a simulated camera, after clicking through the real certificate warning: **PASS** for decoding the QR code and pairing from its link, manual pairing, frames reaching the layer, flip, quality, reconnect, privacy blanking, reload, and stop. Automated test results are recorded on the PR. Real iPhone Safari and Android Chrome, Dell check, and frames reaching an encoder: **NOT RUN**. Public reports disagree on whether iOS Safari allows the camera after clicking through a self-signed certificate warning: **NEEDS CONFIRMATION**.

## Recording files and destination fixes

- Recordings never replace an earlier file. The default name gets the date and time (`recording-20270102-030405.mp4`). A custom name is used while free and gets the date and time after that. Each reconnect writes a new file. The saved setting is unchanged, and the main window shows the file in use.
- "Save a copy" works when the recording path has an apostrophe.
- RTMP stream keys keep a `?query` suffix. Diagnostics mask both parts.
- Settings remember that an SRT server used a passphrase, without the passphrase. After a restart, Go live waits until the passphrase is entered again or the user clicks "Stop requiring encryption".
- Automated tests only. Real UI, Dell, and live servers: **NOT RUN**.

## Safer hiding, stopping, and removal

- While live the hide button reads "Hide and end stream" ("Hide and end recording" when recording) and sits apart from the other buttons. Hiding is still instant and still ends the stream. Once everything has stopped, "Show preview again" on the PC (approved by Colin on Jan 2, 2027) starts a fresh local preview. It starts no stream, restores no earlier frames or replay, and has no remote command. Its note appears on hover and keyboard focus.
- Closing the window during a session asks first, with "Keep streaming" as the default. Rollback, a crash, and Windows shutdown skip the question. The window's Stop button ignores clicks for 1.5 seconds after a start and stays reachable when the right panel is collapsed. Shortcuts and Remote stop at once.
- "Restore previous version" asks before rolling back. Removing a source clears the selection and offers Undo until the layout, camera choice, other sources, or hiding changes.
- SRT destinations have a masked Passphrase box that is never saved. "Stop requiring encryption" offers Undo for each remembered server, and the main panel links to the second destination's passphrase.

Automated tests with simulated capture cover these. Real UI and Dell checks: **NOT RUN**.

## UX review fixes

- Recording to this PC with a live second destination is shown as live on the PC and on Remote. Changing the second destination cancels an open Remote confirmation.
- Invalid characters in a recording path are rejected, and a recording folder that can't be created gets a plain message.
- A Remote hide cancels a "Show preview again" that is still waiting.
- PulseCast remembers which microphones the mute shortcut muted, so after a restart one muted by hand stays muted.
- Both destinations share one list of SRT servers that need encryption, and Undo covers that list. The main panel offers "Stop requiring encryption (second destination)" and its Undo beside "Enter second passphrase".
- Saving a stream key writes the encryption requirement of the server saved with it.

## Frame processing (PR #30)

`CapturePipeBridge` reads back and composes only the newest screen frame in each output slot. `WgcCaptureSource` holds that frame until the slot and reuses its staging texture and frame buffers. `StreamService` skips the per-frame copy when replay, virtual camera, and studio are off. Privacy off discards the held frame. The held-frame test now changes frames from inside the pump's read, so a slow runner cannot miss the output slot (13 of 13 **PASS** in five local runs). Automated tests: **PASS** in Windows CI on `5bff297`; results for the final head are recorded on the PR. Dell hardware check and speed measurement: **NOT RUN**.

## Stream keys stay with their server

Changing the destination or the server (scheme, host, or port) sets the stream key aside in memory and clears both key boxes. Choosing that server again brings the key back. Saved ciphertext is never deleted by a switch. Saving a remembered key also saves its destination, and a small file beside the ciphertext records which server the key belongs to. The ciphertext format is unchanged, and keys from earlier versions load with the saved destination. One key per output is remembered on disk. A key whose server can't be determined stays aside. If an older key can't be pinned, only that output's destination is held back while other settings save. A key typed before its address is fixed to that server when the address field loses focus. Rollback keeps the destination that matches each saved key. Custom SRT and WHIP start with an empty address outside developer options. Real UI and installer rollback: **NOT RUN**.

## Engine timing and overload detection

`CaptureFramePacer` keeps output slots on the wall clock. `CapturePipeBridge` fills missed slots by repeating the latest frame, up to 1 second per catch-up (skipped while the encoder reads too slowly), and repaints overlays on every slot so the camera keeps moving on a static screen. Frames from before privacy off are never repeated. `StreamHealthMonitor` scores the last 3 seconds, excludes repeated frames from the frame rate, and records trigger details in `pipeline-last.json`. Step-down stays click-only with the 500 kbps floor. Automated test results are recorded on the PR. Dell hardware check: **NOT RUN**.

Three intermittent engine test failures were addressed without longer timeouts or changed product behavior. The stall test turns off the slow-write cutoff through a test-only switch, the throwing preview sink test runs outside the parallel tests and reads only frames the pump began writing, and the simulated RTMP reconnect test uses a `cmd.exe` stub and reports its state on timeout. The cause of that reconnect timeout is **NEEDS CONFIRMATION**. Related tests: 30 of 30 **PASS** in five local runs.

`StreamServiceLifecycleTests` and `StreamHealthServiceTests` now run outside the parallel tests, use `cmd.exe` stubs instead of PowerShell, and report launch count, status and redacted failure on timeout. Timeouts and product code are unchanged. `StopAsync_DuringReconnecting_DoesNotHang` had timed out twice in CI while other child-process tests were slow. Heavy CPU load reproduced that locally; what slowed the CI runner is **NEEDS CONFIRMATION**. Both classes: 18 of 18 **PASS** in five local runs, about 3 s in total.

### Startup alignment and repeated-frame warnings

FFmpeg reads one frame and then waits while it connects to the server. Video filled that wait with repeated frames while audio dropped it, which left the two out of step and could keep video repeating frames afterward. For single output, `StartupTimeline` now restarts both timelines together after a stall before output has flowed steadily for 2 seconds, and audio discarded in that wait is not counted as dropped. In a local test with `h264_mf` and a delayed RTMP handshake, a 0.7 s or 1.5 s delay previously dropped 37 or 118 audio chunks, raised an overload warning, and left sync about 250 ms off. With the fix, delays from 0.7 to 2.5 s gave no counted drops, no skipped frames, no warning, and sync within one frame.

While output keeps real time, repeated frames alone now raise the warning only below 70% new frames for about 10 seconds, or below 50% after the usual three samples. That warning clears after 80% new frames for about 5 seconds. The 85% and 0.90x limits for encoder output, the 10-sample warm-up, click-only step-down, and the 500 kbps floor are unchanged. `pipeline-last.json` adds per-stage frame timings. Turning off the second output in the WPF app also turns off a vertical canvas the engine had switched on. The cause of the varying fresh frame rate and the CPU burst in the Jan 2 soak is **NEEDS CONFIRMATION**.

The A/V sync analyzer now finds beeps from their tone level, because the earlier ratio detector fired on background noise, and it pads audio that starts after the video. The cause of the single +60 ms marker on Jan 2 is **NEEDS CONFIRMATION**. The sync status in the app and on the remote page stays hidden until a measured value exists. Measuring it needs a known flash and beep, which ordinary streams lack. CI results are recorded on the PR. Dell retest: **NOT RUN**.

## Reconnect on a static screen and stalled outputs

When a reconnect or encoder fallback replaces the capture bridge, the newest screen frame, without overlays, moves to the new bridge, so a still screen no longer holds up the restart. Overlays are drawn again. A frame from before privacy off is never carried over.

With two outputs, each streaming encoder now has a stall watchdog. If one stops taking video or sound for 15 seconds, it is ended and handled as a dropped connection, which frees the other output. The other output pauses until then. If one output holds up video and the other holds up sound, sound is let past the output holding it for up to 3 seconds to see which one recovers. Only the stuck output is ended and the other gets a fresh 15 seconds. Replacing or closing pipes no longer leaves connection attempts running on the thread pool, which had built up over reconnects and could hold up the healthy output. Single output and a main output that only records are not watched, and the vertical recorder takes part in the same check, though a stuck recorder is still ended without reconnecting. When a watched output also saves a copy, that copy is written as fragmented MP4 so it stays playable after the encoder is ended. The last few seconds can be missing. Asking FFmpeg to quit did not work while it was stalled, and an `rw_timeout` on the network output sometimes fired after the watchdog. The tradeoff is that every such copy is fragmented, even when the stream ends cleanly. File Explorer then leaves its Length column blank, and whether video editors accept these files is NEEDS CONFIRMATION. Single-output copies keep `+faststart`. The second output reconnects onto new pipes (#79). Regression tests failed before the fix and **PASS** after it, including with the bundled FFmpeg. CI results are recorded on the PR. Dell hardware check: **NOT RUN**.

## Clearer remote and phone pages

The remote page asks before starting or ending a session, shows only the button that fits, and labels hiding "Hide and end stream" while live. Hiding stays instant. Sound status reads "Mic muted" or "Mic on". The page reports a stopped or reconnecting output, local recording, plain overload warnings, and the result of each command. It hides actions that are off and disables commands other than hiding while the PC is unreachable. Pairing offers a QR code, masked while live, and a code form behind the same lockout. The phone page shows when the PC has muted its mic or keeps rejecting its sound. Regression tests failed before the fix and **PASS** after it. Real phones: **NOT RUN**.

## Thread pool stalls

The WASAPI capture loops and the FFmpeg stdout and stderr reads block for a whole session, so each now runs on its own thread (`DedicatedThread`). On the thread pool they could hold every worker on a machine with few CPUs, which stalled start and stop for several seconds. The RTMP tests no longer raise the minimum thread count. Regression tests failed before the fix and **PASS** after it. CI results are recorded on the PR. Dell hardware check: **NOT RUN**.

## Preview before going live

Choosing a screen or window starts capture for the preview only. `StreamService.StartPreviewAsync` runs the screen and every bound camera, including phone cameras, through the same compositor with no FFmpeg, pipes, sound, or replay. `Status`, the lanes, `IsBusy`, and `BlocksUpdate` stay idle. Go live continues the same session with the cameras still open, adds sound, and keeps the preview moving until FFmpeg connects. Hiding everything in preview releases the devices and stays hidden until the next Go live or "Show preview again". The preview returns after a stream ends, and closing the app releases the devices. Hosts opt in with `StreamSessionController.CheckReadiness(config, source)`; both the WinForms and WPF windows use it. Automated test results are recorded on the PR. Dell hardware check: **NOT RUN**.

## Saved sound choices, Settings errors, and kept keys

The microphone choice and each channel's volume and mute are saved in `pulsecast.json` and restored at launch. The microphone picker is in the Sound panel, which says that levels appear once a session starts and keeps missing-device notices until they are dismissed or the session ends. Settings shows errors beside the fields, stays open while the bitrate is invalid, and explains why fields are locked during a session. A lasting note under each key box says that a key for another server is kept, and deleting a key saved for another destination asks first. Keys are still cleared as soon as the server changes. Real UI and hardware checks: **NOT RUN**.

## Engine separation

Slice 1 moves `Capture`, `Services`, `Models`, and `Validation` into the UI-free `src/PulseCast.Core` library. `HotkeyKey` replaces WinForms `Keys` with the same names and values, and `UiThreadDispatcher` implements `IUiThreadDispatcher`. Slice 2 moves preferences loading, saved-key restore and persistence, saving at start, and first-run completion from `MainForm` into `PreferencesSession`. The saved-key rules and their tests are unchanged. Slice 3 moves readiness, start/stop, status, lane status, health warnings, click-only step-down, and privacy off into `StreamSessionController`. Slice 4 moves hotkey and remote commands, replay saving, and studio Take into `SessionCommandController`, and the remote listener lifecycle into `RemoteHost`. UI-thread dispatch, timeouts, and lockouts are unchanged. Slice 5 moves camera and mode choices, Use my phone, phone rebinding, layout choice, and studio staging into `CameraLayoutController`. This completes the planned slices. CI results are recorded on the PR. Dell hardware check: **NOT RUN**.

## Camera and screen privacy

Picking a phone, capture card, or virtual camera no longer turns a webcam back on or swaps a chosen one. That device fills the camera slot, or gets its own layer when a chosen webcam holds the slot or a layer of its kind exists. Elgato Facecam counts as a webcam. A camera chosen this session is waited for when unplugged, and changing camera quality keeps a hidden camera hidden. A fresh picker preselects only a webcam. In the Camera layout neither output shows the screen, so a hidden or resized camera reveals black. The vertical output shows the camera, or another connected device when the camera is off, filling the frame (approved Jan 2, 2027). Leaving that layout restores the user's vertical arrangement, and studio mode changes it only on Show this now. Dell hardware check: **NOT RUN**.

## Recovery, accessibility, and small windows

- A failed camera is marked "No video" in the source list and offers "Try again". Retry looks for devices again, is unavailable while everything is hidden, and keeps waiting for an unplugged chosen camera.
- Pipe failures and unknown exceptions show plain wording. The redacted detail appears under Settings > Advanced and is kept in memory only.
- Every live region in the window announces text changes, and highlighted dropdown items have an accent border.
- The summary leads with the recording file name, gives the second destination its own line, and offers "Change folder" and "Open folder". Opened Add and Adjust sections scroll into view, the sound panel height is capped, and on very short screens the window fits the work area and scrolls above a fixed status bar.
- Covered by automated tests only. Narrator, real displays, and real cameras are NOT RUN.

## Saved layouts and sources

`SavedLayouts` in Core keeps the layout, layers, vertical placement, and camera choice in the versioned `pulsecast-layouts.json`, beside `pulsecast.json` so updates keep it. The file has no fields for stream keys or destinations. A missing camera is remembered until it is plugged in or the user picks another, including when it is unplugged mid-session. The camera picker shows the restored webcam. An unreadable file is set aside and defaults load. The screen or window is picked again after each launch. Image layers (approved Jan 2, 2027) load PNG, JPEG, BMP, GIF, and TIFF files, blend PNG transparency, keep their shape inside the box, and reach the preview and both outputs through the same compositor and privacy checks as other layers. The WPF Add list opens a Windows file picker, and saved layouts remember each file's location. A missing or unreadable file draws nothing and is explained in the Sources panel. CI results are recorded on the PR. Dell hardware check: **NOT RUN**.

## WPF interface

Slice 1 (theme and shell) adds `src/PulseCast.Studio`, a .NET 10 WPF app with plain MVVM and no UI kit. It carries over the dark teal and light palettes from `AppTheme.cs` and follows the approved mockup: sources on the left, preview in the center, destination and Go live on the right, sound below, and one status line. Both side panels collapse. Replay, studio mode, and keyboard shortcuts sit under Settings > Advanced. The buttons read "Hide everything" and "Show this now".

Theme switching, panel collapse, and the Settings panel work. Every engine control is disabled until later slices connect it. The installer now ships the WPF app. `tests/PulseCast.Studio.Tests` covers palette parity, AA contrast, layout at 880×640, focus rings, and screen-reader names, and runs in the `studio` CI job. Local run: **PASS** (12 of 12). CI results are recorded on the PR. Dell theme, DPI, and screen-reader checks: **NOT RUN**.

Approved default: after "Hide everything", the stream ends cleanly. This default was chosen on Jan 1, 2027 when Colin skipped the question, and he can change it. The go live slice will connect it here. The setup guide will open automatically on first launch once that slice is built.

The setup guide, sources, and mixer slice adds a three-step setup guide with the logo that opens on first launch. It never handles stream keys, and finishing or skipping it keeps saved keys, including when settings are unreadable. The Sources panel picks layouts and cameras, adds, orders, hides, moves, resizes, and crops layers, restores saved layouts, and pairs a browser phone camera with a QR code. Image layers were added later (see Saved layouts and sources). The mixer has volume, mute, meters, filters, and headphone monitoring with a Listen on picker, with sound delay under Settings > Advanced. Local run with simulated cameras and a stub encoder: **PASS** (54 of 54). Real cameras, real audio, and Dell checks: **NOT RUN**.

Slice 2 connects `PulseCast.Studio` to `PulseCast.Core`: screen picking, preview while live, Go live and stop, Hide everything, status, click-only quality step-down, output settings, and opt-in saved keys. Destination, encoder discovery, sound device, and screen picker rules moved from `MainForm` into `OutputSettings.cs`, and both windows use them. `SessionEvents` delivers engine events to the UI thread and stops the session on close. Hide everything goes through `StreamSessionController.TurnPrivacyOff` (PR #37), which ends a starting or running stream. Settings save when the panel closes, and an unreadable settings file is left alone. A later slice, described below, connects replay, studio mode, hotkeys, and the licenses view. Local run with a stub encoder and fake capture: **PASS** (34 of 34). Real screen picker, real streaming, and Dell checks: **NOT RUN**.

Next WPF slice: first-run guide. It and later screens use the `BrandLogo` control.

## Other platform destination

"Other platform" replaces "Custom RTMP / RTMPS" in both windows and "Custom" in the first-run guide. Settings saved under the old names still load. Switching to it clears a preset server address and keeps a typed one, for the main and "Also send to" destinations. Loading settings never clears an address. The WinForms window now shows the address field as soon as the destination needs it. A cleared address stays empty after a restart. Local run before the review fixes: **PASS** for all 36 WPF tests; WinForms suite 921 of 922, with the known `ReplayBufferTests` reserved-name failure on Windows Server 2022. Final results are on the PR's CI. Dell check: **NOT RUN**.

## Final polish

The WPF app hides the "Local test (MediaMTX)" destination, the test pattern input, and the switch that turns off certificate checks. Setting `PULSECAST_DEV_OPTIONS=1` before launch shows them again for developers. A new install starts on Twitch. A saved local test destination with a custom address or a saved key opens as "Other platform" with the same address, and a local RTMP server can still be entered there. Certificate checks stay on. `PlainMessages` rewrites technical validation, connection, encoder, health, replay, and settings messages for the window, while engine logs keep their wording. The app icon was already in place. Local run with a stub encoder: **PASS** (146 of 146 WPF tests). Dell check: **NOT RUN**.

## Engine performance test in CI

`tools/engine-perf` runs a short, report-only engine measurement in Windows CI. See `tools/engine-perf/README.md`.

## 6.1 phase 4: LGPL FFmpeg and the Windows encoder

Colin chose an LGPL FFmpeg build on Jan 1, 2027. `h264_mf`, shown as **Windows**, replaces `libx264` for Auto fallback, hardware-failure retry, replay saving, and blank, unknown, or old `x264` settings. A follow-up adds a minimal LGPL FFmpeg build in CI with a matching source archive, installer bundling, and an **Open-source licenses** view. The build and its sources are stored in the `ffmpeg-9.0.2-pulsecast2` prerelease. The probe now reads real `-encoders` flag columns such as `V....D`. The 10-sample overload warm-up is unchanged. Details: `docs/FFMPEG.md`.

- Windows N and KN editions need the Media Feature Pack for `h264_mf`. Without it there is no fallback encoder, and replay saving works only through a hardware encoder.
- On busy synthetic content `h264_mf` produced more than a 500 kbps request. Real screen content: **NEEDS CONFIRMATION**.
- Open for Colin: patent review.
- CI results are recorded on PRs #43 and #54.
- WHIP failed with `9.0.2-pulsecast1` because FFmpeg's SChannel DTLS backend mishandles STUN packets and skips `use_srtp`. `9.0.2-pulsecast2` moves DTLS to OpenSSL, checks the receiver's certificate fingerprint, and keeps TLS on SChannel. On a Windows Server 2022 VM, WHIP to local MediaMTX, aiortc, and werift receivers, and rejection of a mismatched fingerprint: **PASS**.
- Real Windows N edition, live network output, and Dell hardware with `9.0.2-pulsecast2`: **NOT RUN**.

## WPF remote, replay, studio mode, and app upkeep

`PulseCast.Studio` now has remote pairing, replay, studio mode, and keyboard shortcuts on top of `SessionCommandController`, `RemoteHost`, and `CameraLayoutController`. `BoundedUiDispatcher` in Core gives remote commands the same bounded wait and 503 behavior as the WinForms dispatcher. Remote Hide everything and Stop take the same path as the window's buttons. The Remote page labels are now "Hide everything" and "Show this now". Replay, studio mode, and shortcuts sit under Settings > Advanced and are saved. Entries apply when the field is finished. An invalid shortcut shows an error and leaves the earlier set working. In studio mode, layout choices from the Sources panel, the remote, and the next-layout shortcut wait under Up next. Up next draws a diagram of the staged layout, because the engine has no second composed picture. Users choose Cut or Fade for the switch.

`Program.cs` runs the Velopack hook, quiet updates, and local crash and session reports. Settings > About opens the reports folder. The licenses view shows the `ThirdPartyLicenses` notices from Core. 6.2 update safety is wired the same way as in WinForms: the staged self-check, Safe Mode, the list of passed checks, and a Go back button. Local run with a stub encoder, loopback remote, and fake update source: **PASS** (74 of 74). Real phone, installed update, real replay encode, and Dell checks: **NOT RUN**.

## WPF parity with WinForms

`PulseCast.Studio` gained a Cut or Fade choice for studio mode and a Vertical toggle under the preview. The toggle turns on when a second destination is chosen, shows the vertical picture before and during a stream, and moves dragging and the Adjust sliders to that picture. The status line reports trouble on the main output while the vertical one continues, where a vertical recording was saved, and an unexpected encoder fallback. Vertical recording hides the unused second address and key. Use my phone is always available, and its errors show whichever source is selected. Sound delay can change while live, and the setup guide offers Other platform. The licenses list includes QRCoder. The certificate file field is removed because the bundled FFmpeg ignores `-ca_file`; WPF drops a saved path and keeps TLS verification on. Local run with a stub encoder and fake capture: **PASS** (84 of 84). Real streaming, installed update, and Dell checks: **NOT RUN**.

## Installer ships the WPF app

`scripts/Build-Installer.ps1` packages `PulseCast.Studio.exe`. The package ID, data folder, bundled FFmpeg, source archive, and update feed are unchanged, so an installed WinForms copy updates to WPF with its settings, saved keys, and layouts, and can go back. `scripts/Test-Installer.ps1` presses Go back through UI Automation. The licenses list adds Velopack and the .NET runtime notices. On a Windows Server 2022 cloud VM with a local feed, updating from WinForms 0.6.1 to WPF 0.6.2 and back: **PASS**. WPF-to-WPF result: **PASS** (0.6.2 to 0.6.4 and back, with bundled FFmpeg). Real GitHub release and Dell checks: **NOT RUN**.

## WinForms app retired

`src/PulseCast.App` is deleted, so the WPF app in `src/PulseCast.Studio` is the only desktop app. `tests/PulseCast.App.Tests` keeps its name and now tests the engine only, and Core keeps the `PulseCast.App.*` namespaces. UI tests moved to `tests/PulseCast.Studio.Tests/Ported*Tests.cs`, including the saved-key, remote, privacy, camera, and dual-output cases. Tests of WinForms-only helpers and omitted informational text were dropped. The camera picker no longer goes blank after a device refresh.

- Local run on a Windows Server 2022 VM with `PULSECAST_CAMERA_BACKEND=sim`: Studio 132 of 132 **PASS**. Engine 1052 of 1053 pass; the one **FAIL** is the known `ReplayBufferTests` `CON.mp4` case on this OS.
- Installer tests, real app launch, and Dell checks: **NOT RUN**.

## RTMP streaming tests in CI

The `rtmp` job in Windows CI runs `tests/PulseCast.Rtmp.Tests`. The tests press Go live in the WPF window and stream through the capture pipes and the bundled FFmpeg to receivers on 127.0.0.1 with dummy keys. The screen and microphone are simulated. They cover decoded video and audio, reconnect after a dropped connection, rejection of an untrusted RTMPS certificate, and two destinations at once. How to run them: `docs/FFMPEG.md`.

- Local run on a Windows Server 2022 VM: 4 of 4 **PASS**. CI results are recorded on the PR.
- Live stream to a real platform and the 30-minute RTMP soak on the Dell: **NOT RUN**.

## Reconnect and encoder fallback fixes

These address three failures from the Dell pass on `bc987a8`.

- While recovering from a dropped stream, a refused connection (FFmpeg exit code -138) is retried. Up to 12 attempts wait 2, 4, 6, 8, then 10 seconds each, 100 seconds in total. A stream that stays up for 60 seconds gets a fresh set. A server that never accepted the first connection still fails at once. No other timeout changed. With Save a copy on, a reconnect keeps the earlier file and continues in a new timestamped one beside it, which the status line names.
- A reconnecting second destination gets new vertical pipes. If both destinations drop, each keeps retrying on the shared capture bridge.
- When a graphics encoder cannot open after the pipes connect, that output relaunches once with `h264_mf`, and the window says so. Network and certificate failures do not trigger this.
- Local run on a Windows Server 2022 VM: 16 of 16 new engine tests **PASS**, with the 10 and 60 second outages simulated by counting the waits. RTMP tests with the bundled FFmpeg: 8 of 8 **PASS**. A real 60 second outage and the Dell retest: **NOT RUN**.

## Background replay encoding

Live replay frames are copied into a one-frame slot and encoded on a background worker with a reused bilinear downscaler. Each frame lasts until the next one arrives, and saving repeats frames on a fixed grid so that timing is kept. Privacy off discards queued and in-flight frames and any save still in progress. Local tests with `PULSECAST_CAMERA_BACKEND=sim`: new replay tests **PASS**. CI results are recorded on the PR. Dell hardware check: **NOT RUN**.

A speed follow-up answers the Jan 2 Dell pass, where replay stored 21–23 frames/s and a 33 s save took 26 s and disturbed the stream. The downscaler now blends rows with SIMD, and a second encoder starts when one keeps dropping frames. Frames are still stored in order and pass the same privacy check. Saving tries the stream's hardware encoder before `h264_mf`, runs FFmpeg at below-normal priority, and stops FFmpeg when the buffer is cleared. On a 4-core cloud VM with synthetic frames, one 1080p frame went from about 9.7 to 7.1 ms. With 35 ms of added work per frame, stored frames went from 21.9 to 29.7 per second. A simulated live loop beside two saves missed 33–38 of 300 slots, down from 239–241. Saving with `h264_mf` stayed near 3.6 s. Hardware save speed and the Dell recheck: **NOT RUN**.

## Timed Fade

In studio mode, choosing Fade makes Take blend from the last shown frame into the new layout over a fixed half second. `CapturePipeBridge` does the blend on the CPU for the landscape and vertical canvases, so the preview, stream, and replay show the same frames. It also works in the preview before going live. Cut stays the default. Hide everything cancels any fade and drops its snapshot at once, and blended frames pass the same privacy checks as other frames. The WPF window offers Fade under Settings > Advanced and takes through `SessionCommandController.Take`. Automated tests with simulated frames: **PASS**; CI results are recorded on the PR. Dell hardware check and real UI: **NOT RUN**.

## Separate vertical recording

Choosing Record to this PC under Also send to records the vertical canvas to its own MP4. `VerticalRecording` in `PulseCast.Core` names a new `vertical-yyyyMMdd-HHmmss.mp4` file for each session in the same folder as the landscape recording. The lane uses the encoder chosen for the session and its own FFmpeg process. A failure stays on that lane. A recorder that blocks the shared capture loop for 15 seconds is ended so landscape output continues. The recorder is never relaunched over its file. On stop, FFmpeg finishes the file and the lane status shows where it was saved, or warns that it may be incomplete. Save a copy still records only the landscape canvas.

This also fixes a startup deadlock in dual output with screen capture: `CapturePipeBridge` held back landscape video until the vertical encoder connected, but that encoder starts only after landscape audio connects, and FFmpeg opens audio only after reading video. When the primary stream reconnects while the second output is running, only the landscape pipes are replaced, so the vertical output continues.

Automated tests: `tests/PulseCast.App.Tests/VerticalRecordingTests.cs`. Replacing a landscape pipe while a frame was still being written to it used to stop the shared capture loop for both outputs; the loop now continues on the new pipe. The primary reconnect test also keeps hold of the old audio pipe, so it can no longer close the replacement pipe by mistake and time out. A run with fake capture and real FFmpeg on a cloud VM produced two finished MP4 files. Dell hardware check: **NOT RUN**.

### Vertical speed and encoder health

Vertical compositing took 53–75 ms per frame on the Dell. `BgraScaler` divided and copied byte by byte for every output pixel, and each frame allocated about 16 MiB. The scaler now computes column offsets once, copies whole pixels, and reuses repeated rows. `CapturePipeBridge` reuses the portrait buffer, and text glyphs are cached. Output pixels are unchanged. On a cloud VM (Xeon Platinum 8559C), 1920x1080 to 1080x1920 went from 10.8 to 0.9 ms per frame, and from 14.0 to 2.5 ms with camera, image, and text layers. Dell re-test: NOT RUN.

The vertical encoder's progress now feeds its own `StreamHealthMonitor`, `vertical_encoder` in the pipeline telemetry, and `verticalEncoder` in local session reports. Quality still steps down only on a click. Tests: `tests/PulseCast.App.Tests/VerticalSpeedAndHealthTests.cs`.

## Milestone 6.3

The OBS comparison method is written in `docs/MILESTONE-6.3.md`. It covers dropped frames, encoder load, and the second canvas. Benchmark run: **NOT RUN**. No results exist. The run sheet and any Dell session need Colin's approval.

## Camera mode probe fix

The Dell live camera tests on `dd109bc` **FAILED** (3 of 3): the camera was found but reported no modes. Evidence: `C:\PulseCast\.evidence\main-dd109bc-camera-20270101-211707`. `NoMoreTypes` held `0xC00D36B3` (`MF_E_INVALIDSTREAMNUMBER`) instead of `0xC00D36B9` (`MF_E_NO_MORE_TYPES`), so every mode listing threw at the end. A test now checks the value against a real source reader. Retest on the Dell with only the constant changed on `dd109bc`: **PASS** (3 of 3). Evidence: `C:\PulseCast\.evidence\main-dd109bc-camera-fix-20270101-212058`.

## Milestone 6.1

Plan: `docs/MILESTONE-6.1.md`. Phase 1 adds `AppDataPaths`. Installed builds (marked by `pulsecast.installed` beside the executable) keep settings and saved-key ciphertext in `%LOCALAPPDATA%\PulseCast\data`. Dev builds and tests are unchanged. Phase 2 adds an unsigned Velopack installer that ships the marker. FFmpeg is not included yet.

Phase 3 adds quiet updates from GitHub Releases. They download in the background and apply when the app closes while idle, or on the next launch if it was closed during a session. `scripts/Test-Installer.ps1 -UpdateFeed` passed on a Windows Server 2022 cloud VM (0.6.1 to 0.6.2 from a local feed; settings and a dummy saved key survived). Updating from a real GitHub release: **NOT RUN** (no release is published). Dell check: **NOT RUN**.

On Jan 2, 2027 Colin approved a separate public releases repository, `bosswinner3000-wq/pulsecast-releases`. Updates, the FFmpeg download, and the FFmpeg source link now point there, with no token in the app. The `ffmpeg-9.0.2-pulsecast1` prerelease was copied there unchanged and both SHA-256 checksums match. `README.md`, `LICENSE`, and Settings > About carry a copyright notice for Colin Letourneau's own code that leaves third-party components under their own licenses. Local tests on a Windows Server 2022 cloud VM: **PASS** (14 update and license tests, 146 Studio tests, FFmpeg bundling from the new repository). No app release is published. Dell check: **NOT RUN**.

Phase 5 adds local crash and per-session performance reports in `%LOCALAPPDATA%\PulseCast\telemetry\reports`, opened from a link in Advanced. Reports hold allowlisted fields only and never leave the PC. Dell check: **NOT RUN**.

### Exact next step
- Phase 4 (bundled FFmpeg) is handled separately. 6.2 update safety follows.

## Live camera capture (PR #22)

Windows Media Foundation BGRA source-reader capture is merged from [PR #22](https://github.com/bosswinner3000-wq/pulsecast/pull/22). Simulated capture remains the CI backend (`PULSECAST_CAMERA_BACKEND=sim`). Live webcam tests still run only when `PULSECAST_LIVE_CAMERA_TEST=1`.

This head hardens camera close/reopen, keeps intentional stops from looking like disconnects, releases each `MFEnumDeviceSources` activate pointer, and applies the still-valid PR #22 review fixes (exact mode identity, probe HRESULT honesty, empty-mode refresh, teardown tracking, first-frame inspector refresh).

PulseCast Dev review follow-up (unfrozen round): camera modes are probed on a background worker and cached per device, cameras in use are never probed, device IDs are always MF symbolic links (a failed listing keeps the last MF list), privacy off releases the camera, unplug HRESULTs are mapped, `MFStartup`/`MFShutdown` are paired, camera frame buffers are reused, and a timed-out Flush defers reader release.

### Cheaper camera compositing

`CameraLayerCapturePump` hands pooled camera frames to `PreviewLayer` without copying. `LayerOverlayCompositor` reads that frame in place, scales it with precomputed offsets in `LayerScaleCache`, and reuses the result until the frame, size, or crop changes. Output pixels match the previous scaler. Landscape and vertical keep separate caches, and clearing a layer (including privacy off) drops both. The default camera mode is unchanged. In one synthetic `tools/engine-perf` run each on a cloud VM, compared with `d61f707`, the camera overlay case went from 7.45 to 6.10 ms median per frame and from 7.03 to 0.00 MiB allocated per frame. Automated test results are recorded on [PR #42](https://github.com/bosswinner3000-wq/pulsecast/pull/42). Dell hardware check and speed measurement: **NOT RUN**.

### Camera mode labels and background listing

`CameraLayoutController.ListModes` gives every mode its own label. Modes that would look alike add the fractional frame rate or the format. The Windows `CameraDeviceHub` starts hot-plug watching and lists devices off the startup thread, retries a failed first listing once, and then selects the first camera. Simulated hubs still list immediately. Automated test results are recorded on the PR. Dell hardware check: **NOT RUN**.

### Next hardware step
- Colin-approved camera check in the app UI, then the batched hardware pass.

### Not claimed
- Camera in the app UI and capture-card frames on the Dell — **NOT RUN**
- Hardware / on-screen / DPI soak — deferred to the batched hardware pass
- Payments, pricing

## Hide everything ends the stream

Choosing Hide everything (still labeled "Privacy off" in the WinForms window; Remote now says "Hide everything") hides output and flushes capture and replay immediately. `StreamSessionController.TurnPrivacyOff` then ends any starting or running session through the normal stop, which asks FFmpeg to quit gracefully so a recording is finished. Status reads "Stream ended. Everything is hidden." ("Recording ended. Everything is hidden." for Record to this PC), and the cover stays until the next Go live or "Show preview again" on the PC. The controller refuses a new start until any stop in progress has finished on the UI thread.

**Default decision:** ending the stream was chosen as the default on Jan 1, 2027, when Colin skipped the question. Colin can change it. Setting `StreamSessionController.EndStreamOnPrivacyOff` to `false` restores the earlier behavior, where the stream keeps running while hidden.

Automated tests with a stub encoder cover hiding first, ending the stream, graceful encoder quit while recording, and hiding during startup. CI results are recorded on the PR. Real recording and Dell hardware check: **NOT RUN**.

## Remote lifetime, masking, and limits

- Remote now lasts while it is used: each valid request extends it by 30 minutes, up to 12 hours in total. Lockouts are unchanged. The app updates the expiry time and shows "Remote expired" when it ends.
- The remote page stops polling after a 403. Missing codes and codes from recent sessions are refused without counting toward a lockout.
- Remote has a phone microphone mute, and the mute shortcut covers both microphones while the phone camera is on. Pressing it again restores only the microphones it muted. Slower commands report their final result in later status.
- While live, the app hides the remote address and code and the phone QR code until the user chooses to show them after a warning.
- Remote listens only on the local network address the phone camera would choose, accepts only local clients, and allows 8 connections per device.

Regression tests failed before the fixes and **PASS** after them. CI results are recorded on the PR. Dell and real phone check: **NOT RUN**.

## Leftover saved-key and remote fixes

- Saved keys: both restore notices (and an unreadable-preferences notice) are shown together. A failed re-save says the previously saved key will come back on the next launch, and that notice survives Go live. Key presence checks treat access errors as "may exist".
- Remote Go live, Stop, and Save replay wait up to 3 seconds off the UI thread and report the outcome. Slower commands answer 202 with `commandPending`. Privacy off stays available while a command runs.
- `UiThreadDispatcher` gives started work a 2-second grace period, then releases the caller.
- Up to 16 already-paired clients keep their own lockout counter when the 256-client table is full. New clients still share the overflow counter.
- Stopping the remote limits an in-flight response write to 1 more second. The 503 on stop is preserved. No automated test covers the shortened write.
- Already fixed before this branch: failed startup delete reporting, failed restore versus cleared key, and delete results from `File.Delete`.
- Not changed: native trackbar and meter styling.

## Stabilization follow-up

- First-run completion now refuses to overwrite unreadable `pulsecast.json` defaults, preserving opt-in DPAPI key reuse across the next launch.
- Two-launch regression coverage exercises both first-run guide outcomes (finish and skip) for primary and also-send-to encrypted keys.
- The stalled-client test keeps its 300 ms server read timeout and five-second test deadlines. Its closure helper now accepts a direct `SocketException` reset as well as EOF or `IOException`; cancellation and timeouts still fail.
- The exact exception in `main` run 52735708284 is **NEEDS CONFIRMATION**: its public annotation contains only the generic test-step exit code.
- The README now names GitHub as the canonical repository.

### CI evidence

- `ff31876e92908978bf274ae4c372f2ba3adbac2a`: push run 52866810740 **PASS**; PR run 52866819731 **PASS**. These runs exercised the real first-run guide OK/Cancel paths.
- `273038556a8ca5accd1ac59f272bb01d6adf74d0`: push run 52868466547 **PASS**; PR run 52868474160 **PASS**. Temporary stage diagnostics and 20 extra stalled-client attempts ran in each job: 42 attempts total, all passed. The temporary instrumentation was removed afterward.
- Final-head push and PR checks remain required and are recorded on PR #20. A green rerun alone is not treated as proof of the original failure's root cause.

## Logo and release wording

The PulseCast logo lives in `assets/brand` as SVG sources with PNG and `.ico` exports. It appears in the WinForms and WPF headers, window and taskbar icons, both `.exe` files, the installer, the WinForms first-run guide, an About section in WPF Settings, the phone remote and phone camera pages (with favicon), and the README. "Early build" wording is gone from the app. The WPF setup guide and the licenses view are not built yet; `Controls/BrandLogo.cs` is ready for them. CI results are recorded on the PR. Dell check: **NOT RUN**.

## Milestone 5.5 notes

### Done
- Optional **Save key for reuse** (off by default). Encrypted with Windows DPAPI `ProtectedData` / `CurrentUser`. Keys stay out of `pulsecast.json`.
- Remote / phone a11y polish; CodeRabbit review fixes.
- **Desktop overhaul increment 1:** `UI/AppTheme.cs`; preview-first shell; chrome live badge; Output / Sources / Session rails; danger Stop.
- **Desktop overhaul increment 2:** Output-card Audio / Advanced bands; title-case field labels; first-run on AppTheme.
- **Desktop overhaul increment 3:** larger Go live / Stop hierarchy; dense single-row activity strip; workspace height bumped for short windows; resize hardening tests at 880×640 and 1280×720; AppTheme button/input styling shared with Sources inspector + mixer; remaining ALL-CAPS labels title-cased.
- **Desktop overhaul finish:** activity label placed in the dense strip; visible Layouts heading; AppTheme walker for buttons/inputs/checkboxes/trackbars/meters/panels; first-run dialog follows AppTheme.
- Missing-mic silence test now polls until the delayed desktop chunk instead of racing a fixed wait.
- Unreadable `pulsecast.json` keeps DPAPI stream-key blobs (infers reuse from ciphertext); failed re-save no longer deletes the previous blob.
- Removed unused `ProtectedData` package reference (NU1510); light accent and control borders meet AA / non-text contrast.
- PR #20 first-run / DPAPI / stalled-client stabilization merged to `main`.
- PR #21 agent safety rules and planning docs merged to `main`.
- PR #23 leftover saved-key and remote fixes merged to `main`.

### Deferred
- Physical hardware / on-screen / DPI checks — batched hardware pass after the Dell live camera test
- Payments, pricing, Phase 6

## How to run unit tests

```powershell
$env:PULSECAST_CAMERA_BACKEND = "sim"
dotnet test .\tests\PulseCast.App.Tests\PulseCast.App.Tests.csproj -c Release
dotnet test .\tests\PulseCast.AvSkew.Tests\PulseCast.AvSkew.Tests.csproj -c Release
```

## Missing sound devices and channel handling

Go live and recording now work on a PC with no microphone or no sound output. That source is left out and the status line says so. With neither device, the mixer still sends clocked silence to FFmpeg and can carry phone audio. If listing devices fails, PulseCast tries the chosen device, or the Windows default when none was chosen. A device lost after it was chosen still ends the session, and a capture fault during startup now ends the wait at once. Surround computer sound asks Windows to convert to stereo and otherwise downmixes center and surround channels itself. "Clearer voice" keeps separate filter state for left and right. Headphone monitoring reads the on/off request before the chosen device, which removes a brief open of the default device. Automated test results are recorded on the PR for `cursor/fix-audio-capture-c33d`. Dell hardware check: **NOT RUN**.

## One-clock audio mixer (PR #38)

`AudioMixPipeline` mixes mic and desktop audio on one clock, producing one 10 ms chunk for every 10 ms elapsed. Each source has its own buffer with a 20 ms cushion, and idle sources contribute silence. Audio captured before FFmpeg connects to the audio pipe is discarded. Automated tests: **PASS** in Windows CI on `835fbdb`; results for the final head are recorded on the PR. Dell hardware check and A/V sync measurement: **NOT RUN**.

## Headphone monitoring

**Monitor** on each mixer source now plays that source locally. It is off by default. `HeadphoneMonitor` in Core holds the device choice and status, and playback runs on its own thread behind a short queue, so a slow or failing device cannot stall or change the live mix. Privacy off and stop end playback.

Monitoring plays on a device other than the one desktop audio records. Only when the PC has a single output device may it share that device: desktop capture then switches to Windows process loopback that leaves out PulseCast, and switches back when monitoring stops or another output device appears. Switching can briefly interrupt desktop audio. Otherwise, or where process loopback is unavailable (before Windows build 20348), monitoring stays silent on the recorded device and asks for another one. Automated test results are recorded on the PR for `cursor/headphone-monitoring-6f99`. Dell hardware check: **NOT RUN**.

## One app copy, update retries, and replay saving

Only one copy of PulseCast can use a settings folder at a time, so a second copy with stale settings cannot delete a saved stream key. A second launch waits up to 5 seconds for a closing copy, then says PulseCast is already open. The staged update check and installer hooks run before this limit, and Velopack relaunches after the old copy exits. An update check that ends with an unexpected exit code is retried on later launches and skips that version only after three failures. Saving a replay with `h264_mf` gets twice the clip length, between 1 and 10 minutes. Reserved replay names such as `CON.mp4` are checked before Windows rewrites them. Automated tests with `PULSECAST_CAMERA_BACKEND=sim`: `AppUpkeepFixTests`. Installer test, real app launch, and Dell checks: **NOT RUN**.

## Milestone 6.2: update safety

Details and the compatibility policy: `docs/MILESTONE-6.2.md`. New versions are unpacked beside the installed one and checked before they apply. One click goes back to the previous version and its settings until the new version runs a clean session. Safe Mode starts after two failed launches or with Shift held. `scripts/Test-Installer.ps1 -UpdateFeed` on a Windows Server 2022 cloud VM: **PASS** (0.6.1 to 0.6.2 and back to 0.6.1 with settings restored, from a local feed). Real GitHub release: **NOT RUN**. Dell check: **NOT RUN**. The extension API (`ExtensionHost`) loads first-party video sources, filters, and outputs through the compatibility policy, refuses them in Safe Mode, and clears them when everything is hidden. One built-in Black and white filter loads. The stream pipeline and app windows do not call it yet, and OBS plugins are not supported. `ExtensionHostTests`: **PASS** (15/15). Dell check: **NOT RUN**. Rollback keeps saved keys when settings are missing, empty, or unreadable.
