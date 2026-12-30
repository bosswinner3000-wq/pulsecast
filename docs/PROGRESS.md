# PulseCast progress

Source of truth for this GitHub workspace: `bosswinner3000-wq/pulsecast`.
Windows CI: `.github/workflows/windows-build.yml` with `PULSECAST_CAMERA_BACKEND=sim`.

## Current

| Milestone | Status |
| --- | --- |
| 1.1–5.5 | Merged on `main` (`ed89042b74816df664d22bb8d77317f91e1278d0`) |
| **5.5 stabilization follow-up** | **In progress on `fix/m55-first-run-and-remote-ci`** |
| Phase 6 | Not started |

## Stabilization follow-up

- First-run completion now refuses to overwrite unreadable `pulsecast.json` defaults, preserving opt-in DPAPI key reuse across the next launch.
- Two-launch regression coverage exercises both first-run guide outcomes (finish and skip) for primary and also-send-to encrypted keys.
- The stalled-client CI failure from `main` run 52735708284 remains under investigation; fresh branch and PR runs are required before calling it resolved.
- The README now names GitHub as the canonical repository.
- Windows CI checks on the active PR are the verification record for this follow-up.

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

### Exact next step
- None for these review fixes. Hardware / on-screen / DPI soak remains deferred to the post-5.5 hardware pass. Phase 6 not started.

### Deferred
- Physical hardware / on-screen / DPI checks — post-5.5 hardware pass
- Payments, pricing, Phase 6

## How to run unit tests

```powershell
$env:PULSECAST_CAMERA_BACKEND = "sim"
dotnet test .\tests\PulseCast.App.Tests\PulseCast.App.Tests.csproj -c Release
dotnet test .\tests\PulseCast.AvSkew.Tests\PulseCast.AvSkew.Tests.csproj -c Release
```
