# Milestone 5.4 — PulseCast Remote app

Roadmap §5.4. Build-only branch for PulseCast Dev handoff (no PR opened by this Project).

## Goal
A local-network phone remote that controls PulseCast (layouts, mute, Go live / Stop) with live status, reusing 3.3 QR pairing and the 5.3 session command surface. Native store apps are a separate product; the 3.3 browser camera page stays the no-install camera path.

## Base
- Branch: `feat/m54-remote-app`
- Stacked on: `feat/m53-replay-studio-hotkeys` @ `a2279ae`
- GitHub SoT: `bosswinner3000-wq/pulsecast`

## Scope delivered
- `ILocalControlSurface` / `LocalControlSurface` — reusable PC control API (Go live, Stop, mic/desktop mute, layout apply/switch, status snapshot); implements `ISessionCommands` for hotkeys
- `RemoteSessionStatus` — streaming plain status, optional 1.6-style load warning (`LoadWarningHolder`), 4.2 mic/desktop sync lines, layout, mute flags
- `PhonePairingSession.RemoteUrl` — same code/host as `/phone`, path `/remote`
- `RemoteControlPage` — no-install remote HTML (layouts, mute mic/desktop, Go live/Stop, status)
- `LocalLanControlRouter` — testable GET pages + GET `/api/remote/status` + POST `/api/remote/command` (pairing-code gated)
- MainForm **PulseCast Remote** button + pairing honesty label; wires surface into hotkey dispatcher
- Platform honesty: native app separate product; browser camera stays 3.3; local network only; camera + remote together
- Docs: this file

## Explicit honesty / deferrals
- **Native store app** — separate product; this milestone ships the LAN control page + PC surface
- **Trusted local HTTPS listener soak** — URL/router contract unit-tested; production TLS host soak is Dev-owned (same as 3.3)
- **1.6 StreamHealthMonitor** — not merged into this stack; remote exposes a plain warning slot via `LoadWarningHolder` for when health monitoring is wired
- Live Dell / phone soak — **NOT RUN** (Dev ownership)
- No GitHub PR from this Project (push-only)

## Acceptance matrix

| Criterion | Status | Evidence |
| --- | --- | --- |
| Pair by QR reusing 3.3 | **PASS** (unit) | `RemoteControlHostTests`, pairing RemoteUrl |
| Switch layouts / mute mic+desktop / Go live / Stop | **PASS** (unit) | router commands + `LocalControlSurfaceTests` |
| Live status: streaming, 1.6 warning slot, 4.2 sync | **PASS** (unit) | status JSON + snapshot tests |
| Camera + remote together same phone | **PASS** (unit) | shared code serves `/phone` and `/remote` |
| Reusable local control interface | **PASS** (unit) | `ILocalControlSurface` + hotkey reuse |
| Platform honesty | **PASS** (unit) | `PulseCastRemote` constants + MainForm label |
| Live soak / Dell | **NOT RUN** | Dev ownership |

## How to run unit tests
```powershell
dotnet test .\tests\PulseCast.App.Tests\PulseCast.App.Tests.csproj -c Release
dotnet test .\tests\PulseCast.AvSkew.Tests\PulseCast.AvSkew.Tests.csproj -c Release
```
