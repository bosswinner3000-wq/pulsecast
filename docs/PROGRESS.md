# PulseCast progress

Source of truth for this GitHub workspace: `bosswinner3000-wq/pulsecast`.
Windows CI: `.github/workflows/windows-build.yml` with `PULSECAST_CAMERA_BACKEND=sim`.

## Current

| Milestone | Status |
| --- | --- |
| 1.1–5.4 | Merged on `main` (`c37ef884a3b71108c9b54f1f032bd65938b08c9e`) |
| **5.5 Publish-ready UI/UX polish** | **Ready on `feat/m55-ui-ux-polish` — PR #19; Windows CI green** |
| Phase 6 | Not started |

## Milestone 5.5 notes

- Optional **Save key for reuse** (off by default). Encrypted with Windows DPAPI `ProtectedData` / `CurrentUser`. Keys stay out of `pulsecast.json`.
- Desktop and PulseCast Remote polish for first-run, status, accessibility, contrast, and resize.
- Physical hardware / on-screen checks deferred to the post-5.5 hardware pass.

## How to run unit tests

```powershell
$env:PULSECAST_CAMERA_BACKEND = "sim"
dotnet test .\tests\PulseCast.App.Tests\PulseCast.App.Tests.csproj -c Release
dotnet test .\tests\PulseCast.AvSkew.Tests\PulseCast.AvSkew.Tests.csproj -c Release
```
