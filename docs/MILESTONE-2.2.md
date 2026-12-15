# Milestone 2.2 — Layers on the preview

Roadmap §2.2. Build-only branch for PulseCast Dev handoff (no PR opened by this Project).

## Goal
Turn the large honest preview into a short overlay graph: drag/resize a camera stub, add image and text from a short list, and keep crop/opacity in a light inspector. No Studio Mode on day one.

## Base
- Branch: `feat/m22-preview-layers`
- Stacked on: `feat/m21-large-honest-preview` @ `3b29acd`
- GitHub SoT: `bosswinner3000-wq/pulsecast`

## Scope delivered
- `PreviewLayerGraph` + short catalog: Your camera (placeholder), Image, Text
- Drag/resize on `HonestPreviewSurface` (normalized canvas coords + corner handles)
- Light inspector (`LayerInspectorPanel`): show/hide, opacity, crop insets, text content — not a new window
- `LayerOverlayCompositor` paints visible layers onto the same BGRA canvas after base compose; `CapturePipeBridge` applies overlays before preview publish and pipe write (receiver matches)
- Workspace keeps the preview dominant; layers sit in a short card beside settings/session

## Explicit honesty / deferrals
- **Camera source** — still deferred. The camera catalog entry is a **stub/placeholder** solid layer with an honesty note. Live UVC/device pick lands with 3.x / the 1.4 camera contract.
- **Studio Mode** — not present; catalog and UI copy say so.
- **Image file picker** — day one uses a built-in solid sample until a path is set; layout/opacity/crop still work.
- Live receiver match / Dell soak — **PulseCast Dev** owns evidence.

## Acceptance matrix

| Criterion | Status | Evidence |
| --- | --- | --- |
| Position/size camera by dragging on preview | **PASS** (local unit) | `PreviewLayerHitTestTests` + surface drag wiring |
| Image and text from a short list | **PASS** (local unit) | `PreviewLayerGraphTests`, `MainFormPreviewLayersTests` |
| Short list; crop/opacity in light inspector | **PASS** (local unit) | `MainFormPreviewLayersTests` |
| No Studio Mode day one | **PASS** | Catalog + UI assertions |
| Camera honesty (stub/placeholder) | **PASS** | Idle status, inspector honesty, this doc |
| Receiver matches overlays | **PASS** (unit path) | `LayerOverlayCompositorTests` + bridge apply-before-publish |
| Live soak / UI click-through | **NOT RUN** | Dev ownership |

## How to run unit tests
```powershell
dotnet test .\tests\PulseCast.App.Tests\PulseCast.App.Tests.csproj -c Release
dotnet test .\tests\PulseCast.AvSkew.Tests\PulseCast.AvSkew.Tests.csproj -c Release
```
