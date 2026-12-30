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
- **Desktop overhaul increment 1 (design system + shell):**
  - Shared `UI/AppTheme.cs` tokens (dark teal identity, spacing, danger/live colors, WCAG helpers)
  - Preview-first root ratios (68% / 20% / 12%), stronger brand header, chrome live badge that tracks stream status
  - Grouped rails labeled **Output · Sources · Session**; Stop uses danger styling; friendlier preview copy
  - Tests: `AppThemeTests`, `MainFormDesktopChromeTests`

### Exact next step
- **Increment 2:** regroup Output card internals into clearer Output / Audio / Advanced bands (section dividers + spacing), keep AutoScroll + Pick-button visibility at 1280×720, add/adjust layout tests.

### Deferred
- Physical hardware / on-screen / DPI checks — post-5.5 hardware pass
- Payments, pricing, Phase 6

## How to run unit tests

```powershell
$env:PULSECAST_CAMERA_BACKEND = "sim"
dotnet test .\tests\PulseCast.App.Tests\PulseCast.App.Tests.csproj -c Release
dotnet test .\tests\PulseCast.AvSkew.Tests\PulseCast.AvSkew.Tests.csproj -c Release
```
