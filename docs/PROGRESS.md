# PulseCast progress

Source of truth for this GitHub workspace: `bosswinner3000-wq/pulsecast`.
Windows CI: `.github/workflows/windows-build.yml` with `PULSECAST_CAMERA_BACKEND=sim`.

## Current

| Milestone | Status |
| --- | --- |
| 1.1–5.4 | Merged on `main` (`c37ef884a3b71108c9b54f1f032bd65938b08c9e`) |
| **5.5 Publish-ready UI/UX polish** | **In progress on `feat/m55-ui-ux-polish` — PR #19** |
| Phase 6 | Not started |

## Milestone 5.5 notes

### Done
- Optional **Save key for reuse** (off by default). Encrypted with Windows DPAPI `ProtectedData` / `CurrentUser`. Keys stay out of `pulsecast.json`.
- Remote / phone a11y polish; CodeRabbit review fixes (timeouts, mute labels, key restore, StreamKeyStore).
- **Desktop overhaul increment 1:** `UI/AppTheme.cs`; preview-first shell (68/20/12); chrome live badge; Output / Sources / Session rails; danger Stop; chrome + contrast tests.
- **Desktop overhaul increment 2:** Output card Audio / Advanced band headers; title-case field labels; first-run guide uses AppTheme tokens; chrome tests cover Audio/Advanced bands.

### Exact next step
- **Increment 3:** tighten session Go-live rail visual hierarchy (primary button size/spacing), activity strip denser status, and short-window resize regressions (Pick + Go live still reachable at 880×640 and 1280×720). Then hardware-deferred DPI/on-screen pass remains out of this cloud run.

### Deferred
- Physical hardware / on-screen / DPI checks — post-5.5 hardware pass
- Payments, pricing, Phase 6

## How to run unit tests

```powershell
$env:PULSECAST_CAMERA_BACKEND = "sim"
dotnet test .\tests\PulseCast.App.Tests\PulseCast.App.Tests.csproj -c Release
dotnet test .\tests\PulseCast.AvSkew.Tests\PulseCast.AvSkew.Tests.csproj -c Release
```
