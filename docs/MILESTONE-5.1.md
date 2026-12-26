# Milestone 5.1 — More outputs

Roadmap §5.1. GitHub pull request into `main` on `bosswinner3000-wq/pulsecast`.

## Goal
SRT and WHIP as additional destinations beside RTMP/RTMPS, Save a copy beside Go live, and a platform-first destination picker (protocol names secondary).

## Base
- Branch: `feat/m51-more-outputs`
- Merged with: `main` (`2bdc9c01ea2fd296ee5d45b465bc2e76e08d1e01`, Milestone 4.2 via PR #13)
- GitHub SoT: `bosswinner3000-wq/pulsecast`

## Scope delivered
- `OutputDestination` catalog: Twitch, YouTube, **Record to this PC**, Local test, Custom RTMP/RTMPS, Custom SRT, Custom WHIP
- FFmpeg publish mux: FLV (RTMP/RTMPS), MPEG-TS (SRT), WHIP (`-f whip` + optional Bearer header)
- **Save a copy** checkbox beside **Go live**; MP4 path in settings; tee mux when recording with a publish destination
- **Record to this PC** record-only MP4 path (no publish URL/key required)
- URL validation for `srt://`, `whip://`, and `https://` WHIP endpoints
- SRT `passphrase=` query bounds (10–79) and WHIP token length bound; validation errors do not echo secrets
- Destination honesty for non-RTMP receiver proof
- Vertical honesty kept from `main`: Save a copy still records the landscape canvas; vertical recording is not wired yet
- RTMPS TLS verify flags from Milestone 1.5 stay on RTMP/RTMPS publish and the FLV tee slave
- Docs: this file; ARCHITECTURE notes SRT, WHIP, and local MP4

## Explicit honesty / deferrals
- **SRT / WHIP receiver proof** — publisher args unit-tested; live receiver soak is PulseCast Dev
- **Save a copy** shares one FFmpeg process with publish (`onfail=abort` on tee slaves)
- **Separate vertical recording** — Milestone 5.2 dual output
- **WHIP Bearer on tee** — `-headers` is a publisher argument; live WHIP+Save a copy soak is not claimed green
- Live Dell soak, live SRT ingest, and live WHIP server — **NOT RUN** (deferred to the post-5.5 hardware/network pass)

## Acceptance matrix

| Criterion | Status | Evidence |
| --- | --- | --- |
| SRT destination in picker + FFmpeg mpegts | **PASS** (unit) | `OutputDestinationTests`, `FfmpegMoreOutputsTests` |
| WHIP destination in picker + FFmpeg whip | **PASS** (unit) | same |
| Save a copy beside Go live | **PASS** (unit) | `MainFormMoreOutputsTests` |
| Record and stream together (tee) | **PASS** (unit) | `FfmpegMoreOutputsTests` |
| Platform / Record to this PC first | **PASS** (unit) | destination catalog order + UI labels |
| Secret redaction for SRT/WHIP | **PASS** (unit) | `MoreOutputsSecurityTests`, `DiagnosticRedactorTests` |
| Non-RTMP receiver-proven | **PARTIAL** | honesty note; Dev soak |
| Live SRT ingest / WHIP server / Dell | **NOT RUN** | deferred to post-5.5 pass |

## How to run unit tests
```powershell
dotnet test .\tests\PulseCast.App.Tests\PulseCast.App.Tests.csproj -c Release
dotnet test .\tests\PulseCast.AvSkew.Tests\PulseCast.AvSkew.Tests.csproj -c Release
```
