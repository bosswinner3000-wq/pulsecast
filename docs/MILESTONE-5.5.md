# Milestone 5.5 — Publish-ready UI/UX polish

GitHub pull request into `main` on `bosswinner3000-wq/pulsecast`.

## Goal
Make the desktop app and PulseCast Remote professional, consistent, and easy to use, while keeping existing streaming behavior and security defaults. Optional encrypted stream-key reuse is off until the user turns it on.

## Base
- Branch: `feat/m55-ui-ux-polish`
- Started from: `main` (`c37ef884a3b71108c9b54f1f032bd65938b08c9e`, Milestone 5.4)
- GitHub SoT: `bosswinner3000-wq/pulsecast`

## Scope delivered
- Optional **Save key for reuse** on the primary stream key and the Also send to key. Both toggles default off
- When enabled, keys are encrypted with Windows DPAPI `ProtectedData` / `DataProtectionScope.CurrentUser` and restored on next launch
- Disabling the toggle or clearing the key deletes the encrypted blob. Corrupt or undecryptable files are deleted and the UI asks for the key again
- Encryption failure never writes plaintext. Keys stay out of `pulsecast.json`, diagnostics, and status text
- First-run guide: clearer Go live copy, DPI scaling, Enter/Escape, accessible names
- Desktop copy, session status, and header no longer use internal milestone jargon
- PulseCast Remote and the phone camera page: skip link, loading/empty/error states, 360px layout, visible focus, `prefers-reduced-motion`, WCAG AA muted text
- **Desktop overhaul increment 1:** shared `AppTheme` design system; preview-first shell; Output / Sources / Session grouping; live status badge; danger Stop; layout/a11y unit tests
- **Desktop overhaul increment 2:** Audio / Advanced bands in Output card; title-case labels; first-run guide on AppTheme
- **Desktop overhaul increment 3:** Go-live rail hierarchy; dense activity strip; short-window resize hardening (880×640 / 1280×720); AppTheme applied across inspector/mixer/buttons/inputs; title-case remaining labels
- **Desktop overhaul finish:** activity strip column fix; visible Layouts grouping; AppTheme on checkboxes/trackbars/meters and the first-run dialog
- Docs: this file, `docs/PROGRESS.md`, `docs/ARCHITECTURE.md`

## Still deferred
- Hardware / on-screen / DPI soak — post-5.5 hardware pass (not part of this cloud overhaul)

## Explicit honesty / deferrals
- Physical hardware, DPI scaling on a real display, and on-screen contrast checks — **NOT RUN** (deferred to the post-5.5 hardware pass)
- Live PulseCast Remote on a phone over Wi-Fi — **NOT RUN** (same hardware pass)
- Phase 6 is not started
- Payments and pricing are out of scope

## Acceptance matrix

| Criterion | Status | Evidence |
| --- | --- | --- |
| Save key for reuse off by default | **PASS** (unit) | `StreamKeyStoreTests`, `MainFormSaveKeyTests` |
| DPAPI CurrentUser round-trip; ciphertext is not plaintext | **PASS** (unit) | `StreamKeyStoreTests.SaveAndLoad_RoundTripsWithDpapi_AndCiphertextIsNotPlaintext` |
| Disable toggle / clear key deletes blob | **PASS** (unit) | store + MainForm tests |
| Corrupt blob handled without crash | **PASS** (unit) | `CorruptBlob_IsUnreadable_AndDeleted_WithoutThrowing` |
| Encryption failure never writes plaintext | **PASS** (unit) | `EncryptionFailure_DoesNotWritePlaintext` |
| Keys stay out of `pulsecast.json` | **PASS** (unit) | `SavePreferences_NeverWritesStreamKeys_EvenWhenReuseFlagsAreOn` |
| Remote loading / focus / reduced motion / 360px | **PASS** (unit) | `RemoteControlHostTests` |
| On-screen / DPI / real phone | **NOT RUN** | post-5.5 hardware pass |

## How to run unit tests
```powershell
$env:PULSECAST_CAMERA_BACKEND = "sim"
dotnet test .\tests\PulseCast.App.Tests\PulseCast.App.Tests.csproj -c Release
dotnet test .\tests\PulseCast.AvSkew.Tests\PulseCast.AvSkew.Tests.csproj -c Release
```
