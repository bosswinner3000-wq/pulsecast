# Live camera capture — Media Foundation BGRA source reader

GitHub pull request into `main` on `bosswinner3000-wq/pulsecast`: [PR #22](https://github.com/bosswinner3000-wq/pulsecast/pull/22).

## Goal
Open real webcam / capture-card frames through an asynchronous Media Foundation source reader and show plain-language capture errors, while keeping `PULSECAST_CAMERA_BACKEND=sim` for CI.

## Base
- Branch: `feat/live-camera-capture`
- Builds on Milestone 3.2 camera listing, binding, and simulated frames
- GitHub SoT: `bosswinner3000-wq/pulsecast`

## Scope
- `WindowsMediaFoundationCameraSource` async BGRA reader, privacy admission, and unexpected-close HRESULT mapping
- Simulated factory when `PULSECAST_CAMERA_BACKEND=sim`
- Capture-pump close/reopen: unexpected close keeps the issue, retries only on hub refresh or camera/mode rebind, and waits for teardown
- Intentional `StopAsync` does not raise `SourceClosed` on the simulated source
- Each `MFEnumDeviceSources` activate pointer is released, including unprocessed slots after a mid-enumeration failure
- Exact mode identity (`IdentityKey`) so 30000/1001 and 30/1 stay distinct
- Probe failures surface mapped Windows privacy / in-use messages; an empty mode list on refresh does not close a live source
- Lazy/cached mode probing on a worker; active cameras are never reopened just to list modes
- Privacy off releases the live camera so its indicator light turns off
- Device IDs are always MF symbolic links; a failed listing keeps the last MF list

## Honesty / deferrals
- Live Dell webcam tests — **PASS** (3 of 3) on `dd109bc` with the `MF_E_NO_MORE_TYPES` fix. Evidence: `C:\PulseCast\.evidence\main-dd109bc-camera-fix-20270101-212058`
- Camera in the app UI and capture-card test — **NOT RUN**
- `PULSECAST_LIVE_CAMERA_TEST=1` hardware tests exist and stay off in CI
- Hardware / DPI / soak — batched hardware pass after the Dell live camera test

## Exact next step
Colin-approved camera check in the app UI, then the batched hardware pass.
