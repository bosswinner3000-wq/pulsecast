# Milestone 3.1 — Layouts and sources

Roadmap §3.1. Build-only branch for PulseCast Dev handoff (no PR opened by this Project).

## Goal
A few named layouts (Screen, Screen and camera, Camera) switchable without a collection manager; a short plain-name source list; show / hide / rearrange on the large preview. Camera and phone stay honest stubs until 3.2 / 3.3.

## Base
- Branch: `feat/m31-layouts-sources`
- Stacked on: `feat/m23-vertical-canvas` @ `7b82ece`
- GitHub SoT: `bosswinner3000-wq/pulsecast`

## Scope delivered
- `NamedLayoutCatalog` + `LayoutSession` — three layouts, no scene/collection wording
- `SourceCatalog` — Your screen, Window, Your camera, Your phone, Capture card, Virtual camera, Image, Text (plain names)
- Addable overlays exclude base capture (screen/window stay in Settings picker)
- Device stubs: camera / phone / capture card / virtual camera with deferred honesty notes
- `PreviewLayerGraph.MoveEarlier` / `MoveLater` — rearrange on the big preview list
- UI: layout combo beside PREVIEW; SOURCES card with Up/Down; layout honesty line under the preview

## Explicit honesty / deferrals
- **Your camera** — stub/placeholder until live UVC contract (3.2)
- **Your phone** — stub until phone-as-a-source (3.3)
- **Capture card / virtual camera** — stubs until 3.2 device support
- **Your screen / Window** — live via existing WGC picker in Settings (not fake overlay tiles)
- **Studio Mode / collection manager** — not present
- Live receiver / Dell soak — **PulseCast Dev** owns evidence

## Acceptance matrix

| Criterion | Status | Evidence |
| --- | --- | --- |
| ≥2 named layouts, no collection manager | **PASS** (local unit) | `NamedLayoutTests`, `MainFormLayoutsSourcesTests` |
| Plain source names (short list) | **PASS** (local unit) | `SourceCatalogTests` |
| Show / hide / rearrange on preview | **PASS** (local unit) | Existing hide + `PreviewLayerReorderTests` + Up/Down UI |
| Camera / phone honesty when deferred | **PASS** | Stub notes + layout honesty labels |
| Live soak / receiver | **NOT RUN** | Dev ownership |

## How to run unit tests
```powershell
dotnet test .\tests\PulseCast.App.Tests\PulseCast.App.Tests.csproj -c Release
dotnet test .\tests\PulseCast.AvSkew.Tests\PulseCast.AvSkew.Tests.csproj -c Release
```
