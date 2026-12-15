# Milestone 5.1 — More outputs

Roadmap §5.1. Build-only branch for PulseCast Dev handoff (no PR opened by this Project).

## Goal
SRT and WHIP as additional destinations beside RTMP/RTMPS, Save a copy beside Go live, and a platform-first destination picker (protocol names secondary).

## Base
- Branch: `feat/m51-more-outputs`
- Stacked on: `feat/m42-audio-sync` @ `661a409`
- GitHub SoT: `bosswinner3000-wq/pulsecast`

## Scope delivered
- `OutputDestination` catalog: Twitch, YouTube, **Record to this PC**, Local test, Custom RTMP/RTMPS, Custom SRT, Custom WHIP
- FFmpeg publish mux: FLV (RTMP/RTMPS), MPEG-TS (SRT), WHIP (`-f whip` + optional Bearer header)
- **Save a copy** checkbox beside **Go live**; MP4 path in settings; tee mux when recording with a publish destination
- **Record to this PC** record-only MP4 path (no publish URL/key required)
- URL validation for `srt://`, `whip://`, and `https://` WHIP endpoints
- Destination honesty for non-RTMP receiver proof
- Vertical honesty updated: landscape Save a copy wired; separate vertical file waits on 5.2
- Docs: this file; ARCHITECTURE future line still notes WHIP (now also SRT in product path)

## Explicit honesty / deferrals
- **SRT / WHIP receiver proof** — publisher args unit-tested; live receiver soak is PulseCast Dev
- **Save a copy** shares one FFmpeg process with publish (`onfail=abort` on tee slaves)
- **Separate vertical recording** — Milestone 5.2 dual output
- **m15 first-run guide / Advanced toggle / RTMPS TLS flags** — not fully ported on this stacked tip; Save a copy + destinations are wired here without the whole 1.5 first-run stack
- Live Dell soak — **NOT RUN** (Dev ownership)

## Acceptance matrix

| Criterion | Status | Evidence |
| --- | --- | --- |
| SRT destination in picker + FFmpeg mpegts | **PASS** (unit) | `OutputDestinationTests`, `FfmpegMoreOutputsTests` |
| WHIP destination in picker + FFmpeg whip | **PASS** (unit) | same |
| Save a copy beside Go live | **PASS** (unit) | `MainFormMoreOutputsTests` |
| Record and stream together (tee) | **PASS** (unit) | `FfmpegMoreOutputsTests` |
| Platform / Record to this PC first | **PASS** (unit) | destination catalog order + UI labels |
| Non-RTMP receiver-proven | **PARTIAL** | honesty note; Dev soak |
| Live soak / Dell | **NOT RUN** | Dev ownership |

## How to run unit tests
```powershell
dotnet test .\tests\PulseCast.App.Tests\PulseCast.App.Tests.csproj -c Release
dotnet test .\tests\PulseCast.AvSkew.Tests\PulseCast.AvSkew.Tests.csproj -c Release
```
