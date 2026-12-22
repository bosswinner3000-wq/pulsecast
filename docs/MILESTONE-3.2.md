# Milestone 3.2 — Cameras and capture cards

Roadmap §3.2. GitHub pull request into `main` on `bosswinner3000-wq/pulsecast`.

## Goal
UVC webcams and UVC capture cards appear by plain name on plug-in, with only the modes they report (e.g. `4K · 30 fps`), wired into the 3.1 layout/source list. Media Foundation / Windows.Media.Capture enumeration on Windows; simulated devices and frames for tests and compile honesty.

## Base
- Branch: `feat/m32-cameras-capture-cards`
- Merged with: `main` (`1e1072c0`, Milestones 1.4–3.1 including the mock/fake CI harness, layout-switch review fixes, and `LICENSE`)
- GitHub SoT: `bosswinner3000-wq/pulsecast`

## Scope delivered
- `CameraDeviceInfo` / `CameraCaptureMode` — plain names + reported modes only (never invent 4K · 120 fps)
- `CameraDeviceHub` + hot-plug watcher (WinRT `DeviceWatcher` on Windows; simulated for tests)
- `WindowsCameraDeviceEnumerator` — Media Foundation device list, DeviceInformation fallback
- `SimulatedCameraDeviceEnumerator.CreateDemo` — UVC webcam, UVC Cam Link, virtual cam, vendor non-UVC honesty
- `CameraLayerBinder` + `LayoutSession` bind into 3.1 Screen / Screen and camera / Camera
- Layout apply keeps M3.1 review behavior: per-layout camera placement, Screen auto-hide restore, honest Custom label
- Basic settings: CAMERA + CAMERA MODE combos; sources Add binds matching device kind
- `CameraLayerCapturePump` copies simulated frames onto bound layers; compositor blits those frames and falls back to stub colors when open fails or a device disconnects
- `ICameraCaptureSourceFactory` — sim solid frames; Windows `TryOpen` returns null until soaked MF capture

## Explicit honesty / deferrals
- **Vendor non-UVC** — listed once Windows exposes the device; PulseCast does not replace the vendor driver
- **MF mode probe** — empty until safe activation; sim supplies deterministic modes for unit tests
- **Live MF frame pump** — factory interface present; Windows `TryOpen` returns null, so a listed Windows camera stays a **placeholder** (`preview capture not active yet`) until soak. Simulated frames still mark the layer live in tests.
- **Your phone** — still deferred (3.3)
- Live USB webcam / HDMI capture card / Dell soak / real GPU encode / live RTMPS — **PulseCast Dev** owns evidence. Mocks cannot replace those.

## Acceptance matrix

| Criterion | Status | Evidence |
| --- | --- | --- |
| UVC webcam + card by plain name | Unit / sim | `CameraDeviceCatalogTests`, hub tests |
| Hot-plug refresh | Unit / sim | `CameraHotPlugTests`, `CameraLayerCapturePumpTests` |
| Modes device reports only | Unit / sim | mode display + AutoPick tests |
| Wire into 3.1 layouts/sources | Unit / STA | `CameraLayoutBindingTests`, `MainFormCamerasTests` |
| Simulated live frames composite with layouts and Vertical | Windows CI mocks | `FakeCaptureCameraPipelineTests`, `StreamServiceCameraIntegrationTests` |
| Disconnect fallback and reconnect recovery | Windows CI mocks | pump + pipe tests |
| Privacy cover survives camera layout | STA / pipe mocks | `MainFormCamerasTests`, camera pipeline tests |
| Vendor non-UVC honesty | Unit / sim | DeckLink sim + catalog honesty |
| MF / Windows.Media.Capture path | **PARTIAL** | Enum live on Windows; capture open deferred |
| Live soak / receiver | **NOT RUN** | Dev ownership |

## How to run unit tests
```powershell
dotnet test .\tests\PulseCast.App.Tests\PulseCast.App.Tests.csproj -c Release
dotnet test .\tests\PulseCast.AvSkew.Tests\PulseCast.AvSkew.Tests.csproj -c Release
```
