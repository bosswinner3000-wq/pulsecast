# Milestone 2.2 — Layers on the preview

Roadmap §2.2. GitHub pull request into `main` on `bosswinner3000-wq/pulsecast`.

## Goal
Turn the large honest preview into a short overlay graph: drag/resize a camera stub, add image and text from a short list, and keep crop/opacity in a light inspector. No Studio Mode on day one.

## Base
- Branch: `feat/m22-preview-layers`
- Merged with: `main` (Milestones 1.4, 1.5, 1.6, and 2.1)
- GitHub SoT: `bosswinner3000-wq/pulsecast`

## Scope delivered
- `PreviewLayerGraph` + short catalog: Your camera (placeholder), Image, Text
- Drag/resize on `HonestPreviewSurface` (normalized canvas coords + corner handles)
- Light inspector (`LayerInspectorPanel`): show/hide, opacity, crop insets, text content — not a new window
- `LayerOverlayCompositor` paints visible layers onto the same BGRA canvas after base compose; `CapturePipeBridge` applies overlays before preview publish and pipe write (receiver matches)
- Workspace keeps the preview dominant; layers sit in a short card beside settings/session
- Fake WGC/WASAPI sources and synthetic BGRA/PCM frames so Windows CI can exercise compose, overlay, preview honesty, privacy, and session start/stop without a Dell

## Explicit honesty / deferrals
- **Camera source** — still deferred. The camera catalog entry is a **stub/placeholder** solid layer with an honesty note. Live UVC/device pick lands with 3.x / the 1.4 camera contract.
- **Studio Mode** — not present; catalog and UI copy say so.
- **Image file picker** — day one uses a built-in solid sample until a path is set; layout/opacity/crop still work.
- Live receiver match / Dell soak / real NVENC-QSV-AMF / Twitch-YouTube RTMPS — **PulseCast Dev** owns evidence. Mocks cannot replace those.

## Acceptance matrix

| Criterion | Status | Evidence |
| --- | --- | --- |
| Position/size camera by dragging on preview | **PASS** (unit) | `PreviewLayerHitTestTests` + surface drag wiring |
| Image and text from a short list | **PASS** (unit) | `PreviewLayerGraphTests`, `MainFormPreviewLayersTests` |
| Short list; crop/opacity in light inspector | **PASS** (unit / STA) | `MainFormPreviewLayersTests`, `MainFormLayerSessionIntegrationTests` |
| No Studio Mode day one | **PASS** | Catalog + UI assertions |
| Camera honesty (stub/placeholder) | **PASS** | Idle status, inspector honesty, this doc |
| Receiver matches overlays | **PASS** (pipe + preview slot) | `LayerOverlayCompositorTests`, `CapturePipeBridgeLayerOverlayTests` |
| Fake capture session + StreamService start/stop | **PASS** (Windows CI mocks) | `FakeCaptureLayerPipelineTests`, `StreamServiceLayerIntegrationTests` |
| Live soak / UI click-through / real GPU encode | **NOT RUN** | Dev ownership |

## How to run unit tests
```powershell
dotnet test .\tests\PulseCast.App.Tests\PulseCast.App.Tests.csproj -c Release
dotnet test .\tests\PulseCast.AvSkew.Tests\PulseCast.AvSkew.Tests.csproj -c Release
```
