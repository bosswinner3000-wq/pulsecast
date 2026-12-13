# Milestone 2.1 — Large honest preview

Roadmap §2.1. Open as GitHub pull request #3 on `bosswinner3000-wq/pulsecast`: https://github.com/bosswinner3000-wq/pulsecast/pull/3

## Goal
Replace the 1.3 placeholder with a large, honest preview of the composed output. The picture is the product; controls orbit it.

## Base
- Review branch: `cursor/m21-review-fixes-2094` (pull request #3, base `main`)
- `main` at `f898bef` already contains Milestones 1.4, 1.5, and 1.6 (compositor, encoders, steady-under-load). This branch keeps that work and adds the large honest preview.

## Scope delivered
- Dominant preview region in `MainForm` (≈62% row vs ≈24% workspace); settings/session orbit below with AutoScroll retained
- `PreviewFrameSlot` + `HonestPreviewSurface`: paints the same letterboxed/cropped/scaled BGRA canvas `CapturePipeBridge` publishes to FFmpeg (extra UI CPU copy; honest, not zero-copy)
- Privacy off clears the preview immediately (cover + reject stale publishes) via `StreamService.PrivacyOff` → `Preview.ShowPrivacyCover`
- Idle/live status documents **camera overlay deferred** until a camera source/picker lands (1.4 deferral / 3.x)

## Explicit deferrals / honesty
- **Camera over screen** — not drawn yet; status text and header say deferred (no fake PiP)
- **GPU-copy reduction** — not started; 1.4 telemetry does not yet justify a new path. Still `cpu-bgra-after-d3d11-readback`
- Receiver match / live soak — **PulseCast Dev** owns evidence (no Dell soaks from this Project)

## Acceptance matrix

| Criterion | Status | Evidence |
| --- | --- | --- |
| Preview larger than controls at default laptop size | **PASS** (local unit) | `MainFormHonestPreviewLayoutTests` |
| Privacy off visible immediately in preview | **PASS** (local unit) | `MainFormHonestPreviewLayoutTests` + `PreviewFrameSlotTests` |
| Preview pixels match letterboxed compositor output | **PASS** (local unit) | `PreviewFrameSlotTests.Publish_MatchesLetterboxedCompositorOutput` |
| Camera overlay honesty documented | **PASS** | Idle status + this doc |
| GPU-copy reduction | **DEFERRED** | No telemetry justification yet |
| Live session matches receiver | **NOT RUN** | Dev / soak ownership |

## How to run unit tests
```powershell
dotnet test .\tests\PulseCast.App.Tests\PulseCast.App.Tests.csproj -c Release
```
