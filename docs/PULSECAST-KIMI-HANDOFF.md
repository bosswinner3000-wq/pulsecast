> **Import note (added Dec 31, 2026):** Imported verbatim from Colin's Dec 30 handoff. Its snapshot is **Dec 30, 2026, ~5 PM CST** — verify live git/CI state before acting on sections 1–2.
> - Since this snapshot, PR #20 ("Fix Milestone 5.5 stabilization issues") was squash-merged to `main` as `7b72347ed0a0719318580d0f971b3f3d1953792a`. The first-run saved-key overwrite and stalled-client test follow-ups are **already merged**; do not re-implement them. See `docs/PROGRESS.md`.
> - `feat/live-camera-capture` currently has uncommitted Media Foundation camera work. Never discard, stash, reset, or overwrite it.

# PulseCast — combined handoff for Kimi

Snapshot: Wednesday, Dec 30, 2026, about 5 PM CST. Combines the knowledge of **PulseCast** (builder) and **PulseCast Dev** (reviewer, CI verifier, merger, Dell hardware tester). You now cover both roles. All times are CST. GitHub PRs: https://github.com/bosswinner3000-wq/pulsecast/pull/N.

## 1. Start here


1. Confirm the repo state read-only: `git ls-remote origin` and check that `main` is still `ed89042b74816df664d22bb8d77317f91e1278d0`. Check the latest CI on `main`, open PRs, and branches.
2. Reply to Colin with a short summary of the repo, the biggest risks, your questions, and a proposed order of work. Ask decisions as explicit clickable choices.
3. **Wait for Colin before changing code.**

In the repo, read `docs/PROGRESS.md`, `docs/ARCHITECTURE.md`, `.github/workflows/windows-build.yml`, then the relevant `docs/MILESTONE-*.md`.

## 2. Exact pausing point and ordered next steps

### Where things stand

- Milestones 1 through 5.5 are merged. `main` is `ed89042b74816df664d22bb8d77317f91e1278d0`, the squash merge of [PR #19](https://github.com/bosswinner3000-wq/pulsecast/pull/19) (Milestone 5.5, publish-ready UI/UX polish) at 4:58 AM CST on Dec 30, 2026, recorded under the `bosswinner3000-wq` account.
- PR #19 head was `feat/m55-ui-ux-polish` at `38fb48329540d0c6754abf35f5ff8451bce897ff`. **Verified:** the squash commit's tree is identical to `38fb4832` (tree `425ea0c2412cd892f2c4b0644d6fd72f6f0be30f`).
- Before merge, both Windows CI runs on `38fb4832` passed ([push 52655010394](https://github.com/bosswinner3000-wq/pulsecast/actions/runs/52655010394), [PR 52655020061](https://github.com/bosswinner3000-wq/pulsecast/actions/runs/52655020061)): 0 warnings, 0 errors, App 670/670, AvSkew 16/16.
- **Current `main` CI is red.** The post-merge [run 52735708284](https://github.com/bosswinner3000-wq/pulsecast/actions/runs/52735708284) built successfully, then App tests finished with 669 passed and 1 failed out of 670. AvSkew and Publish were skipped, so this run produced no artifact. The failure, at 5:03 AM CST Dec 30, was `RemoteSecurityTests.HttpServer_ClosesStalledClient_AfterReadTimeout` (`tests/PulseCast.App.Tests/RemoteSecurityTests.cs:409`): after a stalled client was closed, the follow-up `GET /health` threw `HttpRequestException` / `SocketException` ("An established connection was aborted by the software in your host machine"). The identical code passed both pre-merge runs; cause unknown, **NEEDS CONFIRMATION**.
- **Review status: NEEDS CONFIRMATION.** The PulseCast Dev conversation ends at 7:43 PM CST Dec 29 while it was verifying `38fb4832`. The shared project tracker, which was updated later, records a **HOLD** at `38fb4832`: no blocking issues; the failed re-save, build-warning and contrast fixes are verified; one medium issue remains (the first-run overwrite below). Colin had conditionally approved merging once the fixes were verified green. Who actually merged, and whether Colin approved merging with this issue still open, is unknown.
- **Still present in current `main` (medium, by static reading):** if `pulsecast.json` can't be read or parsed, `LoadPreferencesIntoUi` (`MainForm.cs:2555`) infers saved-key reuse from the existing encrypted files. But the defaults also set `FirstRunCompleted=false`, so `OnShownMaybeFirstRun` (`MainForm.cs:265`) shows the first-run guide. Finishing or skipping it calls `ConfigurationService.MarkFirstRunCompleted()` (`ConfigurationService.cs:200-204`), which writes default preferences with reuse off. If the app closes before Go live, the next launch calls `RestoreSavedStreamKeys` (`MainForm.cs:2716`) and deletes the saved encrypted keys. Existing test `UnreadablePreferences_KeepSavedEncryptedKey_AcrossPersist` doesn't cover this first-run path.
- The remote `feat/m55-ui-ux-polish` branch no longer appears on GitHub; its head is still reachable as `refs/pull/19/head`. Why or by whom it was removed is **NEEDS CONFIRMATION**. Other finished branches remain. `main` is not a protected branch.
- No open PRs and no open issues on GitHub (PRs #1–#19: all merged except #2, which was superseded by #4).
- The single post-5.5 hardware pass has not been recorded as started. Phase 6 has not started. `docs/PROGRESS.md` still describes PR #19 as unmerged.

### Ordered next steps

1. Do the read-only check in section 1 and ask Colin who made the PR #19 merge and whether he accepted the remaining first-run issue.
2. Recommend fixing the two current problems on a new branch from `main` before hardware testing: (a) the first-run guide must not overwrite unreadable preferences or cause saved keys to be deleted; add a regression test across two launches for both finishing and skipping the guide; (b) diagnose the stalled-client test failure with systematic debugging and fix the root cause without weakening the server's timeout behavior. Include a small `docs/PROGRESS.md` update. Colin may instead choose to rerun CI first for (b).
3. Get both Windows CI runs (push and pull request) green with 0 warnings, freeze the branch, review the exact head, and merge only with Colin's approval. Then check post-merge CI on `main`.
4. Tell Colin the Dell is needed and wait for his confirmation. Run the single batched hardware/network pass in section 8.
5. Ask Colin's approval to start Phase 6 at Milestone 6.1, then follow section 9. Save a checkpoint after every milestone.

## 3. Project overview and goals

- PulseCast is a Windows-first livestreaming desktop app (C# WinForms, .NET 10, FFmpeg), focused on simplicity, recovery, and measurable performance. Colin, a streamer, wants a professional UI and user-friendly UX, better than OBS wherever possible, ready for a public paid release.
- Three design rules from the official plan, "PulseCast Roadmap: Beyond OBS":
  1. **Simpler than OBS, not just more capable.** Fewer menus, good defaults, auto-detected hardware encoder, one-click Go live, advanced options hidden until needed.
  2. **Less confusing than OBS.** Plain-English labels ("Your screen", "Video quality"); the next step is always visible.
  3. **Big, honest preview.** The preview dominates the window and shows exactly what viewers get.
- Don't claim a performance win over OBS; no benchmark has been published.
- **Repository:** https://github.com/bosswinner3000-wq/pulsecast is the source of truth since Dec 12, 2026, when it moved from `gitlab.com/pulsecast1/pulsecast`. It is public under an All Rights Reserved `LICENSE` so Colin gets free GitHub Actions. Colin wants free solutions with no hidden usage limits. `README.md` is stale: it still names GitLab as canonical.

## 4. Setup, build, test, run, and CI

Requirements: Windows 10 version 2004 (build 19041) or later, x64. The SDK is pinned in `global.json` to **10.0.404**, with roll-forward disabled and no prereleases. There is no solution file. FFmpeg is not bundled and PulseCast never downloads it; supply a trusted `ffmpeg.exe` (lookup: configured path, then next to the app, then PATH).

PowerShell, from the repo root:

```powershell
git clone https://github.com/bosswinner3000-wq/pulsecast.git
cd pulsecast

# Optional: provision the pinned SDK inside .work/ (dot-source it)
. .\scripts\Ensure-DotNet.ps1

dotnet restore src/PulseCast.App/PulseCast.App.csproj
dotnet build src/PulseCast.App/PulseCast.App.csproj -c Release --no-restore

$env:PULSECAST_CAMERA_BACKEND = "sim"
dotnet test tests/PulseCast.App.Tests/PulseCast.App.Tests.csproj -c Release --blame-hang --blame-hang-timeout 30s --logger "console;verbosity=normal"
dotnet test tests/PulseCast.AvSkew.Tests/PulseCast.AvSkew.Tests.csproj -c Release --blame-hang --blame-hang-timeout 30s

dotnet publish src/PulseCast.App/PulseCast.App.csproj -c Release -r win-x64 --self-contained false -o artifacts/PulseCast
.\artifacts\PulseCast\PulseCast.App.exe
```

-
- `PULSECAST_CAMERA_BACKEND=sim` avoids Media Foundation / DeviceWatcher hangs in automated tests. Clear it (`Remove-Item Env:PULSECAST_CAMERA_BACKEND`) before launching the app to check real devices.
- The publish is framework-dependent, so the PC needs the .NET 10 Windows desktop runtime. Preferences are stored in `pulsecast.json` beside the app executable; encrypted keys are separate files beside it.
- **CI:** `.github/workflows/windows-build.yml`, "PulseCast Windows Build", runs on GitHub-hosted `windows-latest` (15-minute timeout). It triggers on pushes to `main`, `feat/**`, `fix/**`, `cursor/**`, on PRs into `main`, `feat/**`, `cursor/**`, and manually. That's why a feature PR normally has two runs. Newer runs cancel older ones except on `main`. It uploads artifact `PulseCast-win-x64`. A failed App test step skips AvSkew and publishing.
- **A/V sync tools** (`tools/av-skew/README.md`): `PulseCast.AvSkew.FlashBeep` (use `--fullscreen`), `PulseCast.AvSkew.Analyzer` (`analyze --input recording.mp4 --out report.json`), `tools/av-skew/Invoke-AvSkewSoak.ps1`.
- **Legacy or placeholder:** `.gitlab-ci.yml` and `tools/ci/install-windows-runner.ps1` are leftover GitLab CI. `scripts/Benchmark-Process.ps1` only prints a placeholder message.

## 5. Architecture and code map

Pipeline (`docs/ARCHITECTURE.md`): Capture → Queue → Compositor → Encoder → Output (RTMP/RTMPS, SRT, WHIP, or local MP4). Frames still travel through CPU named pipes into FFmpeg; don't describe the path as zero-copy.

All app code is under `src/PulseCast.App/` (about 23,000 lines):

| Area | Key files |
| --- | --- |
| Entry and main window | `Program.cs`, `MainForm.cs` (3,773 lines), `FirstRunGuideForm.cs` |
| Screen and audio capture | `Capture/Wgc/` (Windows Graphics Capture), `Capture/Wasapi/` (mic and desktop loopback), `Capture/CaptureSession.cs`, `CaptureFramePacer.cs`, `CapturePipeBridge.cs` |
| Composition and layouts | `Capture/D3D11FrameCompositor.cs`, `LayerOverlayCompositor.cs`, `PreviewLayerGraph.cs`, `VerticalCanvas*.cs`, `NamedLayoutCatalog.cs`, `LayoutSession.cs`, `SourceCatalog.cs`, `PrivacyGate.cs` |
| Cameras and phones | `Capture/Camera/`, `Capture/Phone/` (`LocalLanHttpServer.cs`, `LocalLanControlRouter.cs`, `PairingSecrets.cs`, `PhonePairingSession.cs`, `PhoneWebAppPage.cs`, `RemoteControlPage.cs`, `PulseCastRemote.cs`) |
| Streaming services | `Services/StreamService.cs`, `FfmpegCommandBuilder.cs`, `FfmpegProbe.cs`, `EncoderSelectionPolicy.cs`, `RepublishRetry.cs`, `OutputDestination.cs`, `DualOutput.cs`, `DestinationLaneSet.cs` |
| Studio extras | `Services/ReplayBuffer.cs`, `ReplayMp4Muxer.cs`, `VirtualCameraOutput.cs`, `StudioMode.cs`, `StudioHotkeys.cs`, `LocalControlSurface.cs` |
| Audio | `Capture/AudioMixer*.cs`, `AudioDelayBuffer.cs`, `AudioFilterLatency.cs` |
| Settings and secrets | `Models/StreamConfig.cs`, `Models/StreamPreferences.cs`, `Services/ConfigurationService.cs`, `StreamKeyStore.cs`, `WindowsDpapiSecretProtector.cs`, `DiagnosticRedactor.cs`, `Validation/StreamConfigValidator.cs` |
| UI | `UI/AppTheme.cs`, `HonestPreviewSurface.cs`, `LayerInspectorPanel.cs`, `AudioMixerStripPanel.cs`, `UiThreadDispatcher.cs`, `CoalescedUiMarshal.cs` |
| Tests | `tests/PulseCast.App.Tests/` (xUnit; fakes in `Fakes/`, mock hardware in `MockHardware*.cs`), `tests/PulseCast.AvSkew.Tests/` |



## 6. Everything built, by milestone

Dates are 2026 merge dates. Test counts are historical CI evidence; "N/M" means N App tests and M AvSkew tests passed. Each PR has a matching `docs/MILESTONE-*.md`.

| Milestone | Landed | What was built and key files | Test evidence |
| --- | --- | --- | --- |
| 1, 1.1, 1.2 — streaming core | GitLab; mirrored to GitHub as `b1aab10` on Dec 12 | Synthetic RTMP streaming through FFmpeg, FFmpeg discovery, Start/Stop lifecycle, key-safe diagnostics. | 30-minute synthetic soak (Dec 4), 20/20 start/stop cycles with no orphan FFmpeg processes, operator RTMPS certificate test. |
| 1.3 — capture | GitLab (!13, !15, !16, !17, !18, !19); same mirror | WGC display/window capture, WASAPI mic and desktop audio, privacy off, A/V skew tools, wall-clock frame pacer, automatic republish on drop. | Dell 15-minute run on Dec 8 passed sync (see section 8). |
| 1.4 — composition, Auto encoder | [PR #1](https://github.com/bosswinner3000-wq/pulsecast/pull/1) → `26fc101`, Dec 13 | D3D scale/crop/letterbox, Auto encoder (NVENC → QSV → AMF → x264), pipeline telemetry. `D3D11FrameCompositor.cs`, `EncoderSelectionPolicy.cs`. | CI 96/13. |
| 1.5 — one-click Go live | [PR #4](https://github.com/bosswinner3000-wq/pulsecast/pull/4) → `f898bef`, Dec 13 ([PR #2](https://github.com/bosswinner3000-wq/pulsecast/pull/2) closed as superseded) | First-run guide, Basic/Advanced settings, RTMPS TLS verification, reconnect, Save a copy recording (one encode, tee to stream and MP4). `FirstRunGuideForm.cs`, `RepublishRetry.cs`. | PR #2: 124/13; PR #4: 148/13. |
| 1.6 — steady under load | PR #4 → `f898bef`, Dec 13 | Plain-words overload warning, click-only lower video quality (500 kbps floor), redacted post-stream summary. `StreamHealthMonitor.cs`. | CI 148/13. |
| 2.1 — large honest preview | [PR #3](https://github.com/bosswinner3000-wq/pulsecast/pull/3) → `20c4b2c`, Dec 13 | Large letterboxed preview of the actual output; clears on privacy. `UI/HonestPreviewSurface.cs`. | CI 166/13; Dell 15- and 30-minute runs passed. |
| 2.2 — preview layers | [PR #5](https://github.com/bosswinner3000-wq/pulsecast/pull/5) → `b9b1f7b`, Dec 20 | Image and text layers; drag, resize, crop inspector. `PreviewLayerGraph.cs`, `LayerInspectorPanel.cs`. | CI 229/13. |
| 2.3 — vertical canvas | [PR #6](https://github.com/bosswinner3000-wq/pulsecast/pull/6) → `e46b389`, Dec 20 | Portrait 9:16 canvas with its own layout and crop. `VerticalCanvas*.cs`. | CI 276/13. |
| 3.1 — layouts and sources | [PR #8](https://github.com/bosswinner3000-wq/pulsecast/pull/8) → `16fb09b`, Dec 22 | Screen, Screen and camera, Camera layouts; plain-named source list. `NamedLayoutCatalog.cs`, `LayoutSession.cs`, `SourceCatalog.cs`. LICENSE followed on `main` as `1e1072c`. | `main` 320/13. |
| Mock hardware CI | [PR #7](https://github.com/bosswinner3000-wq/pulsecast/pull/7) → `4a9e847`, Dec 22 | Mock encoder matrix, RTMPS/recording, overload, preview parity, portrait timing. `docs/MOCK-HARDWARE-TESTS.md`. | 347/13; post-merge run 51110267408 passed. |
| 3.2 — cameras and capture cards | [PR #9](https://github.com/bosswinner3000-wq/pulsecast/pull/9) → `4a8556c`, Dec 23 | Media Foundation enumeration, device classification, hot-plug watching, camera layers. `Capture/Camera/`. Live Windows camera capture is not implemented. | Post-merge run 51476703116 passed. |
| 3.3 — phone as a source | [PR #10](https://github.com/bosswinner3000-wq/pulsecast/pull/10) → `cb832de`, Dec 25 | Use my phone: classifies USB webcam and Phone Link devices; pairing contract and local phone web page. `Capture/Phone/`. | Pre-merge 413/13; post-merge run 51876302603 passed. |
| 3.1/3.2 cleanup | [PR #11](https://github.com/bosswinner3000-wq/pulsecast/pull/11) → `a02da4e`, Dec 25 | Remaining low-severity review fixes from 3.1 and 3.2. | 424/13. |
| 4.1 — audio mixer | [PR #12](https://github.com/bosswinner3000-wq/pulsecast/pull/12) → `758bd7b`, Dec 25 | Mic and desktop volume, mute, level meters. `AudioMixer.cs`, `AudioMixerStripPanel.cs`. | 448/13. |
| 4.2 — audio sync and filters | [PR #13](https://github.com/bosswinner3000-wq/pulsecast/pull/13) → `2bdc9c0`, Dec 26 | Reduce noise, EQ, compressor; declared filter-delay compensation; manual offset. `AudioDelayBuffer.cs`, `FilterSyncCompare.cs`. | 469/16. |
| 5.1 — more outputs | [PR #14](https://github.com/bosswinner3000-wq/pulsecast/pull/14) → `ecb28ce`, Dec 26 | SRT and WHIP publishing. `FfmpegCommandBuilder.cs`, `OutputDestination.cs`. | 526/16. |
| 5.2 — dual output | [PR #15](https://github.com/bosswinner3000-wq/pulsecast/pull/15) → `77e3b89`, Dec 26 | "Also send to": landscape to primary, vertical to second destination, separate status and reconnect. `DualOutput.cs`, `DestinationLaneSet.cs`. | 550/16. |
| 5.3 — replay, virtual camera, studio, hotkeys | [PR #16](https://github.com/bosswinner3000-wq/pulsecast/pull/16) → `417b00b`, Dec 26 | All optional and off by default. Replay buffer (JPEG, 128 MiB cap) saved as MP4; studio preview/program with Take; hotkeys. Defaults: F6 Take, F7 layout, F8 mute, F9 Go live, F10 Stop, F11 Save replay. | 591/16; FFmpeg MP4 faststart smoke test. |
| 5.4 — PulseCast Remote | [PR #17](https://github.com/bosswinner3000-wq/pulsecast/pull/17) → `f6e7d5d`, Dec 27 11:08 AM | Opt-in local HTTP remote web page: layouts, mute, privacy, replay, Take, Go live/Stop, status. Random pairing codes, 30-minute expiry. Merged before its review fixes. | 614/16. |
| 5.4 remote fixes | [PR #18](https://github.com/bosswinner3000-wq/pulsecast/pull/18) → `c37ef88`, Dec 27 11:48 AM | UI-thread dispatch, per-client lockouts, read timeouts, connection cap. `UiThreadDispatcher.cs`. | 634/16, 0 warnings. |
| 5.5 — publish-ready UI/UX | [PR #19](https://github.com/bosswinner3000-wq/pulsecast/pull/19) → `ed89042`, Dec 30 4:58 AM | Optional encrypted saved stream keys; accessible first-run guide, Remote and phone pages; shared theme, preview-first shell, live badge, Output/Sources/Layouts/Audio/Session groups, larger Go live and Stop, support for short windows. `UI/AppTheme.cs`, `StreamKeyStore.cs`. | Pre-merge 670/16; post-merge main failed (section 2). |

**Branches:** 23 remote branches exist, including `main`. Finished feature branches are kept. Besides `main` and the feature/review branches named after the milestones, there is `ci/azure-pipelines-windows` (`75ec1e87`). Verify its purpose before reusing it.

## 7. Honest status

### Built and verified

- The Windows build and automated tests passed on `38fb4832` (same tree as `main`). Current `main` CI is failing as described in section 2.
- Real Dell screen capture, Intel QSV at 1080p30, and A/V sync passed in December on older `main` builds only (section 8).

### Built but untested on hardware

Essentially everything from 2.2 onward that touches devices, networks, or visuals: live RTMPS/SRT/WHIP/dual ingest, real microphone and desktop audio with the mixer and filters, replay saves, hotkeys, Remote on a phone, DPAPI saved keys through a normal user workflow, and the 5.5 interface on a real screen at different DPI settings.

### Already fixed — do not regress

- Frame pacing repeats the latest frame on the wall clock to hold 30 fps when screen capture is slow.
- Auto encoder runtime probe and fallback to x264, including the hardware-fallback deadlock; static screens no longer inflate P95 latency.
- Overload detection works when `drop_frames=0`; 10-sample warm-up; 500 kbps floor; quality never drops without a user click.
- RTMPS verifies TLS certificates.
- Layout switching remembers camera placement per layout, restores auto-hidden sources, and keeps privacy cover on.
- Camera picker: choosing (none) unbinds; picking a capture card keeps that device; cameras stay labeled placeholders until a frame arrives.
- Differential filter-delay compensation and solo-source delay (4.2).
- WHIP uses `https://`, `-authorization`, `-bf 0`, and `+global_header` for tee; `whip://` URLs are rejected.
- Dual output: peer lanes are isolated, vertical pipe cleanup in `StopAsync`, tee escaping of `|`.
- Privacy flushes the replay buffer and hides program frames; stopping the virtual camera clears it.
- Remote commands and status snapshots run together on the UI thread; a waiting request gets 503 when the remote stops; a busy PC is distinguished from a stopped remote; active lockouts aren't evicted.
- Remote page requests have a deadline so a stalled request can't leave every button disabled; first-run steps are readable by screen readers.
- Stream keys are never written to `pulsecast.json`, logs, or diagnostics. Saved keys are DPAPI CurrentUser ciphertext, off by default. Unreadable preferences infer reuse from existing ciphertext; a failed re-save keeps the previous key.
- Build has 0 warnings (NU1510 removed). Light-theme accent text is at least 4.5:1 (review measured ≥5.26:1) and control borders are at least 3:1 in both themes.

### Not built

- **Live Windows camera frames.** Rechecked: `WindowsCameraCaptureSourceFactory.TryOpen` (`SimulatedCameraCaptureSource.cs:150`) always returns null. Real webcams, capture cards, and USB/Phone Link phones are only listed and show placeholders.
- Browser phone camera ingest over WebRTC, and trusted local HTTPS. The LAN server uses plain HTTP.
- Headphone monitoring: the checkbox is "Monitor (mark only)" and plays no audio. Live sync measurement isn't wired into the mixer strip.
- Separate vertical recording. "Also send to" combined with "Record to this PC" is rejected.
- OS virtual camera driver: the virtual camera is an in-process slot.
- Timed Fade blend: studio Take cuts.
- Native store app for the phone remote.
- Persisted layouts and sources.
- Installer, updates, rollback, extensions, published OBS benchmark, OBS import, payments and pricing.

### Known problems

- Main CI failure and first-run saved-key loss (section 2).
- Low-risk leftovers, still present unless noted:
  - Remote Go live and Stop start their tasks without awaiting them (`MainForm.cs:3247-3258`), and Save replay is `async void` (`MainForm.cs:3275`), so the phone can receive 200 before the action finishes.
  - `UiThreadDispatcher` has no time limit once UI-thread work starts.
  - After 256 tracked clients are all locked out, new clients share one overflow lockout counter (`PairingSecrets.cs`).
  - Writing a response can continue up to 5 seconds after the remote stops (`LocalLanHttpServer.cs`).
  - Three minor CodeRabbit comments on PR #19, originally at `MainForm.cs:2718` (failed saved-key delete at startup; one restore notice can hide another), `MainForm.cs:2857` (failed restore versus deliberately cleared key), and `StreamKeyStore.cs:262` (deletion reported from `File.Exists`). Line numbers have shifted, and the full text of these three comments wasn't rechecked.
  - Native trackbars and meters get only basic styling in `AppTheme.cs` and may look platform-default.
  - A failed re-save doesn't tell the user that the old key will return at next launch.
- In the Dec 15 30-minute Dell soak, CPU hit 98% at go-live and a brief "Encoder looks overloaded" warning appeared. Cause still unknown.
- **Docs mismatches:** `README.md` names GitLab; `docs/PROGRESS.md` shows 5.5 as unmerged; several older milestone docs omit the `sim` setting from their test commands; 3.2 and 3.3 status text on the old project tracker is stale; `docs/ARCHITECTURE.md` summarizes the pipeline as a GPU compositor path, but the bridge to FFmpeg is still CPU pipes. Trust the code.

## 8. Hardware test checklist

### Earlier Dell results

- Dec 5: first 60-minute sync attempt stopped after about 9.8 minutes because the receiver timed out.
- Dec 8: second soak ran at about 5.9 fps (led to the frame-pacer fix). Third was interrupted after about 32 minutes at about 29.8 fps. The 1.3 15-minute run passed: 16/16 flash-beep pairs, +16.67 ms settling skew, −26.67 ms drift.
- Dec 15, on `main` `20c4b2ce` (through 2.1), Auto picked Intel Quick Sync at 1080p30, 6000 kbps. Evidence: `C:\PulseCast\.evidence\main-20c4b2ce\`.

| Check | Limit | 15-minute run | 30-minute soak |
| --- | --- | --- | --- |
| Frame rate | 30 fps within 1% | 29.971 fps | 29.995 fps |
| P95 latency | ≤150 ms | 12.914 ms | 31.8 ms |
| Dropped video | ≤1% | 0 / 27,547 | 11 / 54,420 (0.02%) |
| Dropped audio | ≤1% | 0.19% | 0.20% |
| A/V settling skew | ≤50 ms after ≤5 s | −13.3 ms | −13.3 ms |
| A/V drift, first to last pair | ≤33 ms | −3.3 ms | +10 ms |

No full 60-minute soak has been completed. Colin shortened the planned Dec 15 60-minute soak to 30 minutes.

### Preparation

- Give Colin a heads-up and get confirmation before using the Dell. PulseCast Dev was the one allowed to click through the UI.
- Dell Latitude: Intel UHD Graphics 620, built-in webcam, Realtek audio. Clone: `C:\PulseCast\pulsecast`. Scratch builds: `C:\PulseCast\.work`. Evidence: `C:\PulseCast\.evidence`. Preserve existing evidence and don't overwrite earlier reports.
- Older app: `C:\Users\bossc\Downloads\Mobile Devices\PulseCast-win-x64\PulseCast.App.exe`; it may be stale. Build fresh from the exact commit under test.
- Keep the laptop plugged in and awake, close heavy apps, and don't use it during fullscreen FlashBeep runs. 
- Use a local receiver or a private/test stream. Never record real stream keys in evidence.

### Checklist

Record each as PASS, FAIL, NOT RUN, or BLOCKED, with commit hash and evidence path.

1. [ ] **First run and UI:** fresh first-run guide (finish and skip), pick display and window. Check dark and light themes, 100%, 125%/150% DPI if available, windows at 880×640, 1100×760, 1280×720; contrast, keyboard navigation, visible focus, screen reader on the first-run guide.
2. [ ] **Display capture and encoder:** full display and single window; Auto selects QSV; try x264 manually. Record NVENC and AMF as unavailable on this Dell unless other hardware is provided.
3. [ ] **Performance and sync:** 15-minute run with fullscreen FlashBeep against the limits in the table above. Watch for the startup overload warning.
4. [ ] **Long soak:** run a longer soak, ideally the still-outstanding 60 minutes, if Colin agrees on time.
5. [ ] **Preview and privacy:** compare the preview with the receiver; turn privacy off and confirm both clear immediately.
6. [ ] **Overload:** force real load; confirm a plain warning, click-only quality step-down, recovery, and redacted summary.
7. [ ] **Audio:** real mic and Realtek desktop loopback; volume, mute, meters, unplug/replug devices; filters on and off with A/V skew comparison; manual offset. Headphone monitoring: BLOCKED, not wired.
8. [ ] **Layers and layouts:** add image/text layers, drag, resize, crop; switch layouts while live; toggle vertical canvas and measure CPU cost at 1080p30.
9. [ ] **Cameras:** list the built-in webcam, a USB webcam, and a capture card if available; hot-plug during a session. Live pictures are expected to be **BLOCKED** until Windows camera capture is implemented; confirm the UI says so honestly.
10. [ ] **Phone as a source:** Android USB webcam mode and Phone Link connected camera (same blocking limitation); check that Use my phone gives honest instructions. Browser camera ingest: BLOCKED, deferred.
11. [ ] **Outputs:** live RTMPS with valid TLS; SRT; WHIP; Save a copy beside a stream and play the MP4; dual output (landscape + vertical); drop the network and check reconnect for one and both destinations, including one destination failing while the other continues.
12. [ ] **Saved keys:** restart with Save key for reuse off and on; confirm files are encrypted, disabling removes them, and keys are absent from logs and diagnostics. Use a dummy key.
13. [ ] **Replay, virtual camera, hotkeys:** replay soak watching memory (up to 128 MiB), save and play a replay; check virtual camera pickup in Zoom, Discord, or OBS (expected limitation: no driver); check hotkeys while PulseCast is focused and when another app competes; studio mode Take cuts between preview and program.
14. [ ] **Remote:** real phone on the same LAN; Windows Firewall prompt; pairing, wrong code, expiry and revoke; every control and status; stop the remote; view at 360px width.
15. [ ] **Shutdown:** repeated start/stop leaves no orphan FFmpeg processes.

Trusted local HTTPS and the timed Fade blend were deferred and are not pass/fail items for this pass; note them as deferred.

## 9. Remaining roadmap

Order: fix the current issues → hardware pass → 6.1 → 6.2 → 6.3 → Release 1.0 → 7.1. 

**6.1 — Installer and quiet updates.** Install, open, and first-run without hunting for binaries.
- Installer and quiet updates; a reviewed, licensed FFmpeg (or successor) in the normal path.
- Crash and performance telemetry that reuses diagnostic redaction, so keys and destinations never leak.
- Updates must not present a maze of settings.
- Depends on stable source and output contracts from 3.x and 5.x.
- Done when: clean install, first run, and update succeed on a stock Windows PC, and telemetry samples contain no keys.

**6.2 — Update safety and plugin compatibility.**
- Written plugin-compatibility policy: each first-party extension declares supported PulseCast versions; incompatible ones aren't loaded, with a plain explanation.
- Staged updates: install the new version beside the old one and check it before making it the default.
- One-click rollback to the previous working version, kept until the new one has run a clean session.
- Updates wait while streaming or recording.
- Safe Mode starts with extensions off.
- First-party extension API for sources, filters, and outputs, only after those contracts are stable.
- No plugin manager on first launch; rollback button appears only when there is something to roll back to.
- Done when: policy is written; a deliberately incompatible extension is refused clearly; after a test update, one click restores the previous version and its settings; at least one first-party extension loads.

**6.3 — Benchmark protocol.**
- Write a fair OBS benchmark method first, then publish numbers only after running it.
- Include dropped frames and encoder load, including with a second canvas.
- Depends on 1.6, 2.3, and 1.4 telemetry.

**Release 1.0 gate** (Colin's decision; evidence, not a date).
- Every done-when criterion for 1.x–6.x is met, with honest PASS or NOT RUN for hardware evidence.
- A new user can install, run first-run, and go live without opening Advanced.
- All eight OBS complaint rows have their milestones done, or the gap is named.
- OBS benchmark method is written; numbers published only if run.
- Note: earlier done-when criteria include a live camera appearing over the screen and phones appearing in the output, which current code can't satisfy (section 7). Also: two destinations running at once with receiver proof; replay and virtual camera working when enabled.

**7.1 — OBS layout import (after 1.0).** Open a simple OBS collection as a PulseCast layout with a before-and-after preview; refuse a complex collection with a clear reason. Depends on 3.1 and the 6.2 compatibility policy.

**Carried-over deferred work, not assigned to a later milestone:** live Windows camera capture, trusted local HTTPS and browser phone-camera ingest, timed Fade, headphone monitoring, OS virtual camera driver, native phone remote app.

**Never promised:** running OBS plugins unchanged, a browser source, a deep VST rack, wireless phone screen mirroring, or other operating systems. OBS remains ahead on platforms, plugins, and maturity.

## 10. Working rules and engineering standards

### Colin's project rules

- Never push to `main`, merge, delete branches, or force-push without Colin's explicit approval. Work on a branch and open a PR. Keep finished branches. Update a branch from `main` with a normal merge commit.
- Freeze a branch during review; don't push unless fixes are requested. Verify the exact head before merging; CI on an earlier commit doesn't count.
- Ask Colin for decisions with explicit clickable choices, including approval to merge and to start the next milestone.
- Give Colin a heads-up and get confirmation before any work needing the Dell. Prefer Windows CI mock tests; use the Dell only for things that truly need physical hardware. Keep cloud and CI work going while waiting.
- Save a checkpoint at every milestone: branches, tip hashes, open PRs, and the exact next step. Update `docs/PROGRESS.md` and Colin's existing shared visual project tracker rather than creating a new one.
- Use Superpowers-style workflow where useful: brainstorming, written plans, systematic debugging, test-driven development, code review, verification before claiming completion.
- Keep the existing dark teal identity. This overrides the generic visual preference below. No payments or pricing exist.
- Use one coding agent per branch.

### Project engineering standards

1. Read before writing: summarize the repo, biggest risks, questions, and proposed order; wait for the user's answer.
2. Only say something works if it was actually run. End each phase with exact commands and results, and list anything untested.
3. Never invent API details, credentials, legal conclusions, or figures. Mark unconfirmed items `NEEDS CONFIRMATION` and ask.
4. If offline or unable to install packages, say so, continue with what is possible, and list what couldn't be verified.
5. Trust code over docs and point out mismatches.
6. Work in phases, stop to report after each, and keep `docs/PROGRESS.md` updated.
7. Follow the git safety rules above.
8. Leave legal, business, and money decisions to Colin; list them with an owner and status.
10. Treat older or generated instruction files as notes, and flag outdated ones.
12. Separate status into built, built but untested, already fixed (do not regress), not built, and known problems.
13. Never commit secrets or hard-code passwords. Use environment variables, keep `.env.example` current, and never log passwords, tokens, or payment details.
14. Secure defaults: no default credentials. Keep real-money or irreversible actions behind a feature flag that stays off until approved.
15. Use stable, matching dependency versions and real migrations. Verify unusual or prerelease versions.
16. Money and data-critical code: whole numbers or decimals (never floats), atomic operations, double-spend protection, an audit trail, and a reconcile check.
17. Include unit, integration, and end-to-end tests plus CI; a fresh clone should be easy to run from the README.
18. Web UI: polished, accessible, responsive from 360px to desktop, WCAG AA contrast, keyboard navigation, visible focus, `prefers-reduced-motion`, no critical axe issues, Lighthouse 90+ on mobile, and loading, empty, and error states.
19. Honest, specific copy: no guaranteed outcomes, label examples, no fake testimonials or invented numbers, don't imitate another company's name, logo, or layout.

## 11. Open decisions and suggested improvements

### Open decisions and NEEDS CONFIRMATION

- Who merged PR #19, and did Colin accept merging with the first-run saved-key issue still open? The tracker recorded HOLD at the merged commit.
- Why is `feat/m55-ui-ux-polish` no longer on GitHub?
- Is the main CI failure a test flake or a real server bug?
- When to implement live camera capture: it should be decided before or as part of planning the hardware pass, because several camera and phone tests can't pass without it.
- When to schedule trusted local HTTPS, Fade, audio monitoring, and the virtual camera driver.
- Use a normal or Administrator window for Dell tests; duration of the long soak.
- The GitHub Project board https://github.com/users/bosswinner3000-wq/projects/1 was never filled because the connector lacked Projects access. An anonymous request on Dec 30 returned 404; its contents are **NEEDS CONFIRMATION**.
- Paid release: pricing, payment provider, code signing, and FFmpeg distribution license are Colin's decisions. None are built.

### Suggested improvements

1. Fix the first-run overwrite and the failing main test together in one small PR.
2. Implement live Media Foundation camera capture before or during the hardware cycle, if Colin agrees.
3. Refresh the README and older milestone docs so every test command sets the simulated camera backend.
4. Split the 3,773-line `MainForm.cs` into smaller files gradually, without changing behavior.
5. Ask Colin whether to protect `main` with required PRs and CI, and update the GitHub Action versions.
