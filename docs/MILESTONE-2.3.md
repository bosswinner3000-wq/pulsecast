# Milestone 2.3 — Vertical canvas

Roadmap §2.3. GitHub pull request into `main` on `bosswinner3000-wq/pulsecast`.

## Goal
A second portrait canvas from the same sources/layers, with its own crop and layout; a Vertical toggle beside the large preview for honest WYSIWYG; telemetry that counts the second canvas load. No Studio Mode.

## Base
- Branch: `feat/m23-vertical-canvas`
- Merged with: `main` (Milestones 1.4, 1.5, 1.6, 2.1, and 2.2 including the mock/fake CI harness)
- GitHub SoT: `bosswinner3000-wq/pulsecast`

## Scope delivered
- `VerticalCanvas` + `VerticalLayerPlacement` — portrait defaults (1080×1920), own crop insets, per-layer portrait layout distinct from landscape
- `VerticalCanvasCompositor` — crops the landscape base, fits into portrait, applies the same layer sources at vertical placements
- `CapturePipeBridge` composes the portrait when Vertical is enabled (before landscape overlays mutate the shared base buffer) and publishes `VerticalPreview`
- `PipelineTelemetry` counts `vertical_canvas_frames` / `vertical_canvas_compose_ms_mean` in the session JSON and summary
- UI: **Vertical** checkbox beside the PREVIEW header; `HonestPreviewSurface` switches to the portrait slot and portrait drag/resize
- Honesty labels for dual destination (5.2) and Save a copy
- Fake WGC/WASAPI sources and synthetic BGRA frames so Windows CI can exercise portrait compose, preview framing, layer placement, pipe/preview parity, and session start/stop without a Dell

## Explicit honesty / deferrals
- **Studio Mode** — not present; Vertical is a second canvas orientation, not preview/program.
- **Dual destination** — portrait is previewed; sending landscape + vertical to two platforms waits on **Milestone 5.2**.
- **Save a copy of vertical** — Milestone 1.5 local recording is now on `main` and still records the landscape encode canvas. Vertical recording/encode to a second file is **not wired**.
- Camera remains a stub/placeholder (same as 2.2).
- Live receiver / Dell soak / real NVENC-QSV-AMF / Twitch-YouTube RTMPS — **PulseCast Dev** owns evidence. Mocks cannot replace those.

## Acceptance matrix

| Criterion | Status | Evidence |
| --- | --- | --- |
| Second portrait canvas, own crop/layout | **PASS** (unit) | `VerticalCanvasTests`, `VerticalCanvasCompositorTests` |
| Vertical toggle beside large preview | **PASS** (STA) | `MainFormVerticalCanvasTests` |
| Honest WYSIWYG for portrait | **PASS** (unit / pipe) | Vertical preview slot + compositor from same sources |
| Telemetry counts second canvas | **PASS** (unit) | `PipelineTelemetryVerticalTests` |
| Fake capture + StreamService start/stop | **PASS** (Windows CI mocks) | `FakeCaptureVerticalPipelineTests`, `StreamServiceVerticalIntegrationTests` |
| Recording / dual-dest honesty documented | **PASS** | This doc + UI honesty label |
| No Studio Mode | **PASS** | UI assertions |
| Live soak / dual platform / real GPU encode | **NOT RUN** | Dev / Milestone 5.2 |

## How to run unit tests
```powershell
dotnet test .\tests\PulseCast.App.Tests\PulseCast.App.Tests.csproj -c Release
dotnet test .\tests\PulseCast.AvSkew.Tests\PulseCast.AvSkew.Tests.csproj -c Release
```
