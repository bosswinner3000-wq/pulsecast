# Milestone 3.3 — Phone as a source

Roadmap §3.3. GitHub pull request into `main` on `bosswinner3000-wq/pulsecast`.

## Goal
**Use my phone** in Basic settings next to Your camera: USB webcam mode when the phone appears as a camera, Windows connected camera (Phone Link), and a no-install browser / Wi-Fi pairing path where feasible. Wired into the 3.1/3.2 source list. Remote control is **5.4 — not built here**.

## Base
- Branch: `feat/m33-phone-as-source`
- Merged with: `main` (`4a8556c33529a308d81bd85b0d8f3653c700f739`, Milestone 3.2 cameras & capture cards and PR #7 mock hardware CI tests)
- GitHub SoT: `bosswinner3000-wq/pulsecast`

## Scope delivered
- `CameraDeviceKind.Phone` + classifier heuristics (Android Webcam, Phone Link / Connected camera / Link to Windows, Pixel/Galaxy webcam names)
- Sim demo includes `Pixel 8 Android Webcam` with reported modes only
- `SourceCatalog` **Your phone** is a live device path with platform-limit honesty; listed phones stay placeholders until frames arrive
- `CameraLayerBinder` binds `PhoneStub` layers from the device hub; CAMERA picker `(none)` unbinds phone layers; empty mode lists keep the chosen phone id
- `CameraLayerCapturePump` treats phone layers like other bound devices: simulated frames can mark the layer live in tests; Windows Media Foundation `TryOpen` still returns null
- `PhonePairingSession` — short code / URL contract kept for later soak; UI does not claim a live QR or port 8787 listener
- `PhoneWebAppPage` — no-install HTML: flip camera, mute mic, quality (720p / 1080p / best), Reconnecting; local phone preview only; no chat / tipping / remote control
- `PhoneUseMyPhoneFlow` — prefer plugged/linked phone; otherwise the UI says Wi-Fi browser pairing is not wired yet
- Basic UI: **Use my phone** button + honesty label pointing at USB webcam mode or Phone Link
- Phone layers blit live frames in the compositor the same way cameras do
- CAMERA `(none)` stays unbound across webcam selection and device refresh
- Hot-plug refresh unbinds a phone layer when the bound device disappears
- Windows Mobile devices settings URI documented (`ms-settings:mobile-devices`) for first-time Phone Link

## Explicit honesty / deferrals
- **Placeholder until frames** — a listed USB / Phone Link device is not shown as live until a capture pump copies a frame. Windows `TryOpen` returns null, so hardware phones stay placeholders until soak
- **Wi-Fi browser pairing** — not wired in this build: no QR is drawn and nothing listens on port 8787
- **WebRTC ingest** — pairing page + session state are unit-tested; live MediaStream→PC ingest is **PARTIAL** until a trusted local HTTPS soak on hardware
- **Local HTTPS listener** — URL/code contract is ready; production TLS host soak is Dev-owned
- **Android USB webcam / Windows connected camera** — not guaranteed on every phone; Continuity Camera is Mac-only
- **Wired HDMI via capture card** — already covered by 3.2 card path when an adapter is used
- **Remote control** — Milestone 5.4 only
- Live iPhone / Android connection, Dell webcam / GPU / RTMPS soak — **PulseCast Dev** owns evidence. Mocks cannot replace those.

## Acceptance matrix

| Criterion | Status | Evidence |
| --- | --- | --- |
| USB phone webcam by plain name | Unit / sim | `PhoneAsSourceTests`, classifier + sim demo |
| Windows connected / Phone Link naming | Unit | classifier theory cases |
| Use my phone prefers plugged phone | Unit | `PhoneUseMyPhoneFlow` |
| Wi-Fi pairing UI stays honest (no live QR / 8787 claim) | Unit / STA | `MainFormPhoneTests`, catalog honesty |
| Browser page plain controls, no install | Unit | `PhoneWebAppPage` HTML assertions |
| Wire into 3.1/3.2 source list | Unit | binder + catalog live |
| Listed phone stays placeholder until frames | Unit | `PhoneAsSourceTests`, picker honesty |
| Live phone frames render in composed output | Unit | `LayerOverlayCompositorTests` |
| CAMERA `(none)` unbinds phone layers | Unit | `CameraPickerHonestyTests` |
| `(none)` stays unbound after webcam + refresh | STA / unit | `MainFormPhoneTests`, `PhoneLayerBindingTests` |
| Hot-plug unbinds a missing phone | STA / unit | `MainFormPhoneTests`, `PhoneLayerBindingTests` |
| WebRTC ingest to receiver | **PARTIAL** | honesty note; soak deferred |
| Live soak / Dell / real phone | **NOT RUN** | Dev ownership |

## How to run unit tests
```powershell
dotnet test .\tests\PulseCast.App.Tests\PulseCast.App.Tests.csproj -c Release
dotnet test .\tests\PulseCast.AvSkew.Tests\PulseCast.AvSkew.Tests.csproj -c Release
```
