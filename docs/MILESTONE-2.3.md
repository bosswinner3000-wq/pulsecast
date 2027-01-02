# Milestone 2.3 — Vertical canvas

Roadmap §2.3. GitHub pull request into `main` on `bosswinner3000-wq/pulsecast`.

## Goal
A second portrait canvas from the same sources/layers, with its own crop and layout; a Vertical toggle that switches the large preview to portrait for honest WYSIWYG; telemetry that counts the second canvas load. No Studio Mode.

## Base
- Branch: `feat/m23-vertical-canvas`
- Merged with: `main` (Milestones 1.4, 1.5, 1.6, 2.1, and 2.2 including the mock/fake CI harness)
- GitHub SoT: `bosswinner3000-wq/pulsecast`

## Scope delivered
- `VerticalCanvas` + `VerticalLayerPlacement` — portrait defaults (1080×1920), own crop insets of the **landscape encode canvas**, per-layer portrait layout distinct from landscape
- `VerticalCanvasCompositor` — crops that landscape base, fits into portrait (`FitCrop`), applies the same layer sources at vertical placements
- `CapturePipeBridge` composes the portrait on the encode pump when Vertical is enabled (before landscape overlays mutate the shared base buffer) and publishes `VerticalPreview`. The FFmpeg pipe stays landscape.
- `PipelineTelemetry` counts `vertical_canvas_frames` / `vertical_canvas_compose_ms_mean` in the session JSON and summary
- UI: **Vertical** checkbox beside the PREVIEW header switches the large preview to the portrait slot; `HonestPreviewSurface` uses portrait drag/resize; inspector crop edits `VerticalCanvas` crop while Vertical is on and does not mutate landscape layer crop
- Honesty labels state portrait **preview only**: vertical recording and dual destination are not wired
- Fake WGC/WASAPI sources and synthetic BGRA frames so Windows CI can exercise portrait compose, preview framing, layer placement, pipe/preview parity, and session start/stop without a Dell

## Explicit honesty / deferrals
- **Studio Mode** — not present; Vertical is a second canvas orientation, not preview/program.
- **Preview only** — portrait is previewed. Dual destination waits on **Milestone 5.2**. Vertical recording was **not wired** in 2.3; Record to this PC under Also send to now provides it. Milestone 1.5 Save a copy still records the landscape encode canvas.
- Camera remains a stub/placeholder (same as 2.2).
- **1080p30 CPU cost** of portrait composition on the encode thread is **untested on hardware**.
- Live receiver / Dell soak / real NVENC-QSV-AMF / Twitch-YouTube RTMPS — **PulseCast Dev** owns evidence. Mocks cannot replace those.

## Acceptance matrix

| Criterion | Status | Evidence |
| --- | --- | --- |
| Second portrait canvas, own crop/layout | Unit / mock CI | `VerticalCanvasTests`, `VerticalCanvasCompositorTests`, `LayerInspectorVerticalCropTests` |
| Vertical toggle switches the large preview to portrait | STA / mock CI | `MainFormVerticalCanvasTests` |
| Portrait framed from the landscape encode canvas | Unit / pipe mocks | `CapturePipeBridgeVerticalTests`, compositor crop/fit |
| Telemetry counts second canvas | Unit | `PipelineTelemetryVerticalTests` |
| Fake capture + StreamService start/stop | Windows CI mocks | `FakeCaptureVerticalPipelineTests`, `StreamServiceVerticalIntegrationTests` |
| Recording / dual-dest honesty | UI + this doc | Preview-only labels; recording and dual dest not wired |
| No Studio Mode | STA | UI assertions |
| 1080p30 portrait compose CPU on encode thread | **NOT RUN** | Hardware / Dev |
| Live soak / dual platform / real GPU encode | **NOT RUN** | Dev / Milestone 5.2 |

## How to run unit tests
```powershell
dotnet test .\tests\PulseCast.App.Tests\PulseCast.App.Tests.csproj -c Release
dotnet test .\tests\PulseCast.AvSkew.Tests\PulseCast.AvSkew.Tests.csproj -c Release
```
