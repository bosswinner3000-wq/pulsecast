# Milestone 4.1 — Audio mixer

Roadmap §4.1. Build-only branch for PulseCast Dev handoff (no PR opened by this Project).

## Goal
A slim mixer on the 1.3 WASAPI mic + desktop path: plain names, level, mute, optional monitoring, and noise reduction / EQ / compressor **off until asked**. Keep default-device policy and privacy/stop flush behavior.

## Base
- Branch: `feat/m41-audio-mixer`
- Stacked on: `feat/m33-phone-as-source` @ `1c1f0d4`
- GitHub SoT: `bosswinner3000-wq/pulsecast`

## Scope delivered
- `AudioMixer` + `AudioMixerChannel` — Microphone / Desktop audio plain names
- Level (0–100%), mute, optional monitoring per source (monitoring off by default)
- Optional filters off until asked: **Reduce noise** (soft gate), **EQ** (gentle presence), **Compressor**
- Mix path applies channel processing before mic+desktop sum in `CaptureSession`
- Shared mixer instance via `StreamService.Mixer` so controls work during a live session
- Privacy off / stop still flushes queues and resets meters
- Default device pickers unchanged (`Default microphone` / `Default desktop audio`)
- Slim `AudioMixerStripPanel` under the mic/desktop pickers in Basic settings (not a new workspace)
- Honesty label: multi-source routing later; monitoring soak separate

## Explicit honesty / deferrals
- **Multi-source routing** — mic + desktop only; per-layout / per-source buses wait for later (3.x-richer graphs)
- **Monitoring playback** — optional mark is wired; live speaker/headphones soak is **PulseCast Dev** evidence (PARTIAL until proven)
- **Deep VST / filter latency compensation** — Milestone 4.2 (`feat/m42-audio-sync`)
- Live Dell soak — **NOT RUN** (Dev ownership)

## Acceptance matrix

| Criterion | Status | Evidence |
| --- | --- | --- |
| Plain Mic / Desktop names | **PASS** (unit) | `AudioMixerTests`, MainForm strip labels |
| Level + mute during session path | **PASS** (unit) | process + CaptureSession wiring |
| Optional monitoring control | **PASS** (unit) / soak **NOT RUN** | defaults off; honesty note |
| Filters off until asked | **PASS** (unit) | noise / EQ / compressor tests |
| At least one useful filter | **PASS** (unit) | Reduce noise gate |
| Default-device policy kept | **PASS** | unchanged WASAPI resolvers |
| Privacy / stop flush | **PASS** (unit) | meters reset + queue flush |
| Multi-source routing | **DEFERRED** | honesty string |
| Live soak / Dell | **NOT RUN** | Dev ownership |

## How to run unit tests
```powershell
dotnet test .\tests\PulseCast.App.Tests\PulseCast.App.Tests.csproj -c Release
dotnet test .\tests\PulseCast.AvSkew.Tests\PulseCast.AvSkew.Tests.csproj -c Release
```
