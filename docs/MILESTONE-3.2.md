# Milestone 3.2 — Cameras and capture cards

Roadmap §3.2. Build-only branch for PulseCast Dev handoff (no PR opened by this Project).

## Goal
UVC webcams and UVC capture cards appear by plain name on plug-in, with only the modes they report (e.g. `4K · 30 fps`), wired into the 3.1 layout/source list. Media Foundation / Windows.Media.Capture enumeration on Windows; sim for tests and compile honesty.

## Base
- Branch: `feat/m32-cameras-capture-cards`
- Stacked on: `feat/m31-layouts-sources` @ `c6f6712`
- GitHub SoT: `bosswinner3000-wq/pulsecast`

## Scope delivered
- `CameraDeviceInfo` / `CameraCaptureMode` — plain names + reported modes only (never invent 4K · 120 fps)
- `CameraDeviceHub` + hot-plug watcher (WinRT `DeviceWatcher` on Windows; simulated for tests)
- `WindowsCameraDeviceEnumerator` — Media Foundation device list, DeviceInformation fallback
- `SimulatedCameraDeviceEnumerator.CreateDemo` — UVC webcam, UVC Cam Link, virtual cam, vendor non-UVC honesty
- `CameraLayerBinder` + `LayoutSession` bind into 3.1 Screen / Screen and camera / Camera
- Basic settings: CAMERA + CAMERA MODE combos; sources Add binds matching device kind
- `ICameraCaptureSourceFactory` — sim solid frames; Windows open returns null until soaked MF capture

## Explicit honesty / deferrals
- **Vendor non-UVC** — listed once Windows exposes the device; PulseCast does not replace the vendor driver
- **MF mode probe** — empty until safe activation; sim supplies deterministic modes for unit tests
- **Live MF frame pump** — factory interface present; Windows `TryOpen` returns null (soak / Dev)
- **Your phone** — deferred here; delivered in Milestone 3.3
- Live receiver / Dell soak — **PulseCast Dev** owns evidence

## Acceptance matrix

| Criterion | Status | Evidence |
| --- | --- | --- |
| UVC webcam + card by plain name | **PASS** (unit / sim) | `CameraDeviceCatalogTests`, hub tests |
| Hot-plug refresh | **PASS** (unit / sim) | `CameraHotPlugTests` |
| Modes device reports only | **PASS** (unit / sim) | mode display + AutoPick tests |
| Wire into 3.1 layouts/sources | **PASS** (unit) | `CameraLayoutBindingTests`, MainForm camera picker |
| Vendor non-UVC honesty | **PASS** | DeckLink sim + catalog honesty |
| MF / Windows.Media.Capture path | **PARTIAL** | Enum live on Windows; capture open deferred |
| Live soak / receiver | **NOT RUN** | Dev ownership |

## How to run unit tests
```powershell
dotnet test .\tests\PulseCast.App.Tests\PulseCast.App.Tests.csproj -c Release
dotnet test .\tests\PulseCast.AvSkew.Tests\PulseCast.AvSkew.Tests.csproj -c Release
```
