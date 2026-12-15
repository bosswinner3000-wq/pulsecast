# Milestone 2.3 — Vertical canvas

Roadmap §2.3. Build-only branch for PulseCast Dev handoff (no PR opened by this Project).

## Goal
A second portrait canvas from the same sources/layers, with its own crop and layout; a Vertical toggle beside the large preview for honest WYSIWYG; telemetry that counts the second canvas load. No Studio Mode.

## Base
- Branch: `feat/m23-vertical-canvas`
- Stacked on: `feat/m22-preview-layers` @ `af7effb`
- GitHub SoT: `bosswinner3000-wq/pulsecast`

## Scope delivered
- `VerticalCanvas` + `VerticalLayerPlacement` — portrait defaults (1080×1920), own crop insets, per-layer portrait layout distinct from landscape
- `VerticalCanvasCompositor` — crops the landscape base, fits into portrait, applies the same layer sources at vertical placements
- `CapturePipeBridge` composes the portrait when Vertical is enabled (before landscape overlays mutate the shared base buffer) and publishes `VerticalPreview`
- `PipelineTelemetry` counts `vertical_canvas_frames` / `vertical_canvas_compose_ms_mean` in the session JSON and summary
- UI: **Vertical** checkbox beside the PREVIEW header; `HonestPreviewSurface` switches to the portrait slot and portrait drag/resize
- Honesty labels for dual destination (5.2) and Save a copy

## Explicit honesty / deferrals
- **Studio Mode** — not present; Vertical is a second canvas orientation, not preview/program.
- **Dual destination** — portrait is previewed (and can later be recorded); sending landscape + vertical to two platforms waits on **Milestone 5.2**.
- **Save a copy of vertical** — local recording (“Save a copy”) lives on the Milestone **1.5** stack and is **not merged** into this m22-based branch. Vertical recording/encode to a second file is therefore **not wired** here. When 1.5 recording lands on this line, wire a vertical record path then.
- Camera remains a stub/placeholder (same as 2.2).
- Live receiver / Dell soak — **PulseCast Dev** owns evidence.

## Acceptance matrix

| Criterion | Status | Evidence |
| --- | --- | --- |
| Second portrait canvas, own crop/layout | **PASS** (local unit) | `VerticalCanvasTests`, `VerticalCanvasCompositorTests` |
| Vertical toggle beside large preview | **PASS** (local unit) | `MainFormVerticalCanvasTests` |
| Honest WYSIWYG for portrait | **PASS** (unit path) | Vertical preview slot + compositor from same sources |
| Telemetry counts second canvas | **PASS** (local unit) | `PipelineTelemetryVerticalTests` |
| Recording / dual-dest honesty documented | **PASS** | This doc + UI honesty label |
| No Studio Mode | **PASS** | UI assertions |
| Live soak / dual platform | **NOT RUN** | Dev / Milestone 5.2 |

## How to run unit tests
```powershell
dotnet test .\tests\PulseCast.App.Tests\PulseCast.App.Tests.csproj -c Release
dotnet test .\tests\PulseCast.AvSkew.Tests\PulseCast.AvSkew.Tests.csproj -c Release
```
