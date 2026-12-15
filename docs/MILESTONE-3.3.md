# Milestone 3.3 — Phone as a source

Roadmap §3.3. Build-only branch for PulseCast Dev handoff (no PR opened by this Project).

## Goal
**Use my phone** in Basic settings next to Your camera: USB webcam mode when the phone appears as a camera, Windows connected camera (Phone Link), and a no-install browser / Wi-Fi pairing path where feasible. Wired into the 3.1/3.2 source list. Remote control is **5.4 — not built here**.

## Base
- Branch: `feat/m33-phone-as-source`
- Stacked on: `feat/m32-cameras-capture-cards` @ `c1c5ea9`
- GitHub SoT: `bosswinner3000-wq/pulsecast`

## Scope delivered
- `CameraDeviceKind.Phone` + classifier heuristics (Android Webcam, Phone Link / Connected camera / Link to Windows, Pixel/Galaxy webcam names)
- Sim demo includes `Pixel 8 Android Webcam` with reported modes only
- `SourceCatalog` **Your phone** is live (not a deferred stub) with platform-limit honesty
- `CameraLayerBinder` binds `PhoneStub` layers from the device hub
- `PhonePairingSession` — short code, QR URL payload, Connected / Reconnecting copy
- `PhoneWebAppPage` — no-install HTML: flip camera, mute mic, quality (720p / 1080p / best), Reconnecting; no chat / tipping / remote control
- `PhoneUseMyPhoneFlow` — prefer plugged/linked phone; else show QR pairing
- Basic UI: **Use my phone** button + pairing honesty label
- Windows Mobile devices settings URI documented (`ms-settings:mobile-devices`) for first-time Phone Link

## Explicit honesty / deferrals
- **WebRTC ingest** — pairing page + session state are unit-tested; live MediaStream→PC ingest is **PARTIAL** until a trusted local HTTPS soak on hardware
- **Local HTTPS listener** — URL/code contract is ready; production TLS host soak is Dev-owned
- **Android USB webcam / Windows connected camera** — not guaranteed on every phone; Continuity Camera is Mac-only
- **Wired HDMI via capture card** — already covered by 3.2 card path when an adapter is used
- **Remote control** — Milestone 5.4 only
- Live receiver / Dell soak — **PulseCast Dev** owns evidence

## Acceptance matrix

| Criterion | Status | Evidence |
| --- | --- | --- |
| USB phone webcam by plain name | **PASS** (unit / sim) | `PhoneAsSourceTests`, classifier + sim demo |
| Windows connected / Phone Link naming | **PASS** (unit) | classifier theory cases |
| Use my phone prefers plugged phone | **PASS** (unit) | `PhoneUseMyPhoneFlow` |
| QR / pairing code when none plugged | **PASS** (unit) | pairing session + MainForm control |
| Browser page plain controls, no install | **PASS** (unit) | `PhoneWebAppPage` HTML assertions |
| Wire into 3.1/3.2 source list | **PASS** (unit) | binder + catalog live |
| WebRTC ingest to receiver | **PARTIAL** | honesty note; soak deferred |
| Live soak / Dell | **NOT RUN** | Dev ownership |

## How to run unit tests
```powershell
dotnet test .\tests\PulseCast.App.Tests\PulseCast.App.Tests.csproj -c Release
dotnet test .\tests\PulseCast.AvSkew.Tests\PulseCast.AvSkew.Tests.csproj -c Release
```
