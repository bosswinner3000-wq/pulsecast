# Milestone 5.4 — PulseCast Remote app

Roadmap §5.4. GitHub pull request into `main` on `bosswinner3000-wq/pulsecast`.

## Goal
A local-network phone remote that controls PulseCast with live status, reusing 3.3 pairing codes and the 5.3 session command surface. Native store apps are a separate product; the 3.3 browser camera page stays the no-install camera path.

## Base
- Branch: `feat/m54-remote-app` (review fixes on `fix/m54-remote-review`)
- Merged with: `main` (`417b00bb6fc10f93576dcfc440396965bbc012d3`, Milestones 1.1 through 5.3)
- GitHub SoT: `bosswinner3000-wq/pulsecast`

## Scope delivered
- `ILocalControlSurface` / `LocalControlSurface` — reusable PC control API (Go live, Stop, mic/desktop mute, layout apply/switch, Save replay, Take, Privacy off, status snapshot); implements `ISessionCommands` for hotkeys
- `RemoteSessionStatus` — streaming plain status, 1.6 health warning, 4.2 mic/desktop sync lines, layout, mute flags, privacy/replay/studio/virtual-camera/Also-send-to status
- `PhonePairingSession.RemoteUrl` — same code/host as `/phone`, path `/remote`
- Pairing codes from `RandomNumberGenerator`, expires after 30 idle minutes or 12 hours in total, revoke on Stop remote / app exit, constant-time compare
- `RemoteControlPage` — no-install remote HTML (layouts, mute, privacy, save replay, take, Go live/Stop, status) with keyboard focus, reduced-motion, and disconnected/error copy
- `LocalLanControlRouter` — GET pages + GET `/api/remote/status` + POST `/api/remote/command` (pairing-code gated); unauthenticated `/health` only
- `LocalLanHttpServer` — opt-in TcpListener, off until **PulseCast Remote** is tapped; Stop remote / form close / dispose shut the socket down
- Each remote command and its status snapshot run together on the WinForms UI thread; stopping the remote releases any waiting request
- Failed pairing attempts are rate-limited per client IP and expire after a 30-second window; valid polls do not clear them, and active lockouts are never evicted
- The listener drops stalled requests after 5 seconds and caps simultaneous connections at 16, with at most 8 per device; it binds one local address
- Missing or spoofed Host/Origin, path traversal, oversized bodies, numeric layouts, and malformed JSON are rejected
- Pairing codes and remote URLs are scrubbed by `DiagnosticRedactor`
- MainForm **PulseCast Remote** button + pairing honesty label; settings keep M5.3 Advanced / Save a copy / TLS rows
- Platform honesty: native app separate product; browser camera stays 3.3; local network only; camera + remote together
- Docs: this file and `docs/ARCHITECTURE.md`

## Explicit honesty / deferrals
- **Native store app** — separate product; this milestone ships the LAN control page + PC surface
- **Trusted local HTTPS listener soak** — this build serves local HTTP on the Wi-Fi; production TLS host soak is deferred
- **Use my phone camera QR** — USB / Phone Link stay the live camera path; browser camera ingest remains partial
- **Privacy resume from the phone** — Privacy off is immediate; from the phone, capture resumes only on the next Go live (the PC also offers "Show preview again")
- Live Dell / phone over real LAN / Windows Firewall prompts — **NOT RUN** (deferred to the post-5.5 lump-sum hardware pass)

## Acceptance matrix

| Criterion | Status | Evidence |
| --- | --- | --- |
| Pair by code and local URL reusing 3.3 | **PASS** (unit) | `RemoteControlHostTests`, pairing RemoteUrl |
| Switch layouts / mute mic+desktop / Go live / Stop | **PASS** (unit) | router commands + `LocalControlSurfaceTests` |
| Save replay / Take / Privacy off from remote | **PASS** (unit) | `RemoteSecurityTests.Router_SaveReplayTakeAndPrivacy_DriveSurface` |
| Live status: streaming, 1.6 warning, 4.2 sync, 5.3 flags | **PASS** (unit) | status JSON + snapshot tests |
| Camera + remote together same phone | **PASS** (unit) | shared code serves `/phone` and `/remote` |
| Reusable local control interface | **PASS** (unit) | `ILocalControlSurface` + hotkey reuse |
| Crypto pairing, constant-time compare, expiry/revoke | **PASS** (unit) | `RemoteSecurityTests` |
| Auth on control/state, rate-limit, host/origin, body/path limits | **PASS** (unit) | `RemoteSecurityTests` |
| Remote HTTP commands reach a live MainForm on the UI thread | **PASS** (integration) | `MainFormRemoteHttpTests` |
| Remote server off by default and stops cleanly | **PASS** (unit) | MainForm + `HttpServer_ServesRemote_ThenStopsCleanly` |
| Settings layout at 1100×760 and 880×640 | **PASS** (unit) | `MainFormRemoteTests.RemoteControls_StayReachable_WithoutOverlap` |
| Platform honesty | **PASS** (unit) | `PulseCastRemote` constants + MainForm label |
| Live soak / Dell / real phone Wi-Fi | **NOT RUN** | post-5.5 hardware pass |

## How to run unit tests
```powershell
dotnet test .\tests\PulseCast.App.Tests\PulseCast.App.Tests.csproj -c Release
dotnet test .\tests\PulseCast.AvSkew.Tests\PulseCast.AvSkew.Tests.csproj -c Release
```
