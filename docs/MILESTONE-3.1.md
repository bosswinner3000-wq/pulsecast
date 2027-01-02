# Milestone 3.1 — Layouts and sources

Roadmap §3.1. GitHub pull request into `main` on `bosswinner3000-wq/pulsecast`.

## Goal
A few named layouts (Screen, Screen and camera, Camera) switchable without a collection manager; a short plain-name source list; show / hide / rearrange on the large preview. Camera and phone stay honest stubs until 3.2 / 3.3.

## Base
- Branch: `feat/m31-layouts-sources`
- Merged with: `main` (Milestones 1.4, 1.5, 1.6, 2.1, 2.2, and 2.3 including the mock/fake CI harness)
- GitHub SoT: `bosswinner3000-wq/pulsecast`

## Scope delivered
- `NamedLayoutCatalog` + `LayoutSession` — three layouts, no scene/collection wording
- `SourceCatalog` — Your screen, Window, Your camera, Your phone, Capture card, Virtual camera, Image, Text (plain names)
- Addable overlays exclude base capture (screen/window stay in Settings picker)
- Device stubs: camera / phone / capture card / virtual camera with deferred honesty notes
- `PreviewLayerGraph.MoveEarlier` / `MoveLater` — rearrange on the big preview list
- Layout apply writes camera geometry under the graph lock; the capture pump paints from `SnapshotVisiblePaint`
- Camera placement is remembered per layout: the first visit uses defaults; later visits restore a user drag/resize
- Screen auto-hides visible device stubs and restores those same stubs when leaving Screen; stubs the user hid stay hidden
- If a device stub is added or un-hidden while Screen is selected, the honesty line switches to `Layout: Custom` instead of claiming screen-only
- UI: layout combo beside PREVIEW; SOURCES card with Up/Down; layout honesty line under the preview
- Fake WGC sources and stub FFmpeg so Windows CI can exercise layout switches, source stubs, privacy cover, and portrait canvas interaction without a Dell

## Explicit honesty / deferrals
- **Your camera** — stub/placeholder until live UVC contract (3.2)
- **Your phone** — stub until phone-as-a-source (3.3)
- **Capture card / virtual camera** — stubs until 3.2 device support
- **Your screen / Window** — live via existing WGC picker in Settings (not fake overlay tiles)
- **Studio Mode / collection manager** — not present
- **Layouts and sources** — session state only in 3.1; they are not written to `pulsecast.json`. They are now saved in `pulsecast-layouts.json` (see `docs/PROGRESS.md`)
- **Screen layout** — hides currently visible device stubs (camera / phone / card / virtual camera) and leaves Image / Text. Leaving Screen restores stubs that Screen hid automatically. Adding or un-hiding a device stub while Screen is selected changes the honesty line to Custom.
- Live camera, phone ingest, Dell soak, real GPU encode — **PulseCast Dev** owns evidence. Mocks cannot replace those.

## Acceptance matrix

| Criterion | Status | Evidence |
| --- | --- | --- |
| ≥2 named layouts, no collection manager | Unit / STA | `NamedLayoutTests`, `MainFormLayoutsSourcesTests` |
| Plain source names (short list) | Unit / STA | `SourceCatalogTests`, `MainFormLayoutsSourcesTests` |
| Show / hide / rearrange on preview | STA | Inspector Up/Down/Show wiring in `MainFormLayoutsSourcesTests` |
| Camera / phone honesty when deferred | Unit / STA | Stub notes + layout honesty labels |
| Layout switch on fake capture + stub FFmpeg | Windows CI mocks | `FakeCaptureLayoutPipelineTests`, `StreamServiceLayoutIntegrationTests` |
| Privacy cover survives layout switch | STA / pipe mocks | `MainFormLayoutsSourcesTests`, layout pipeline tests |
| Vertical crop/placement independent of named layout (since Jan 2, 2027 the Camera layout shows only the camera; the saved arrangement returns afterward) | Pipe mocks | `FakeCaptureLayoutPipelineTests`, `StreamServiceLayoutIntegrationTests` |
| Layouts/sources kept out of `pulsecast.json` | Unit | `LayoutPersistenceTests` |
| User camera placement survives layout round-trip | Unit / compositor | `NamedLayoutTests`, `LayerOverlayCompositorTests` |
| Screen restores auto-hidden device stubs | Unit / STA | `NamedLayoutTests`, `MainFormLayoutsSourcesTests` |
| Screen label stays honest after add/unhide | Unit / STA | `NamedLayoutTests`, `MainFormLayoutsSourcesTests` |
| Live camera / phone / Dell soak | **NOT RUN** | Dev ownership; deferred to 3.2 / 3.3 |

## How to run unit tests
```powershell
dotnet test .\tests\PulseCast.App.Tests\PulseCast.App.Tests.csproj -c Release
dotnet test .\tests\PulseCast.AvSkew.Tests\PulseCast.AvSkew.Tests.csproj -c Release
```
