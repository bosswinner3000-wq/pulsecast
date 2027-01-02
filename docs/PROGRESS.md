# PulseCast progress

Source of truth for this GitHub workspace: `bosswinner3000-wq/pulsecast`.
Windows CI: `.github/workflows/windows-build.yml` with `PULSECAST_CAMERA_BACKEND=sim`.

## Current

| Milestone | Status |
| --- | --- |
| 1.1–5.5 | Merged on `main` |
| **5.5 stabilization follow-up (PR #20)** | **Merged** (`7b72347ed0a0719318580d0f971b3f3d1953792a`) |
| **Agent safety rules and planning docs (PR #21)** | **Merged** (`4aa9694a7be0566d974721d87044598af4f233c6`) |
| **Live camera capture (PR #22)** | **In progress on `feat/live-camera-capture`** |
| Phase 6 | Not started |

## Live camera capture (PR #22)

Windows Media Foundation BGRA source-reader capture is on `feat/live-camera-capture` for [PR #22](https://github.com/bosswinner3000-wq/pulsecast/pull/22). Simulated capture remains the CI backend (`PULSECAST_CAMERA_BACKEND=sim`). Live webcam tests still run only when `PULSECAST_LIVE_CAMERA_TEST=1`.

This head hardens camera close/reopen, keeps intentional stops from looking like disconnects, releases each `MFEnumDeviceSources` activate pointer, and applies the still-valid PR #22 review fixes (exact mode identity, probe HRESULT honesty, empty-mode refresh, teardown tracking, first-frame inspector refresh).

PulseCast Dev review follow-up (unfrozen round): camera modes are probed on a background worker and cached per device, cameras in use are never probed, device IDs are always MF symbolic links (a failed listing keeps the last MF list), privacy off releases the camera, unplug HRESULTs are mapped, `MFStartup`/`MFShutdown` are paired, camera frame buffers are reused, and a timed-out Flush defers reader release.

### Exact next step
- Colin-approved Dell live camera test (`PULSECAST_LIVE_CAMERA_TEST=1` and a real UI camera check), then the batched hardware pass.

### Not claimed
- Live webcam / capture-card frames on the Dell — **NOT RUN**
- Hardware / on-screen / DPI soak — deferred to the batched hardware pass
- Phase 6, payments, pricing

## Milestone 5.5 notes

### Done
- Optional **Save key for reuse** (off by default). Encrypted with Windows DPAPI `ProtectedData` / `CurrentUser`. Keys stay out of `pulsecast.json`.
- Remote / phone a11y polish; CodeRabbit review fixes.
- Desktop overhaul increments through AppTheme finish, as previously recorded.
- PR #20 first-run / DPAPI / stalled-client stabilization merged to `main`.
- PR #21 agent safety rules and planning docs merged to `main`.

### Deferred
- Physical hardware / on-screen / DPI checks — batched hardware pass after the Dell live camera test
- Payments, pricing, Phase 6

## How to run unit tests

```powershell
$env:PULSECAST_CAMERA_BACKEND = "sim"
dotnet test .\tests\PulseCast.App.Tests\PulseCast.App.Tests.csproj -c Release
dotnet test .\tests\PulseCast.AvSkew.Tests\PulseCast.AvSkew.Tests.csproj -c Release
```
