# Milestone 4.1 — Audio mixer

Roadmap §4.1. GitHub pull request into `main` on `bosswinner3000-wq/pulsecast`.

## Goal
A slim mixer on the 1.3 WASAPI mic + desktop path: plain names, level, mute, optional monitoring, and noise reduction / EQ / compressor **off until asked**. Keep default-device policy and privacy/stop flush behavior.

## Base
- Branch: `feat/m41-audio-mixer`
- Merged with: `main` (`a02da4e91a75cecaead73f36b58f534d47420620`, Milestone 3.3 phone as a source and PR #11 M3.1/M3.2 cleanup)
- GitHub SoT: `bosswinner3000-wq/pulsecast`

## Scope delivered
- `AudioMixer` + `AudioMixerChannel` — Microphone / Desktop audio plain names
- Level (0–100%), mute, optional monitoring mark per source (monitoring off by default)
- Optional filters off until asked: **Reduce noise** (soft gate), **EQ** (gentle presence), **Compressor**
- Mix path applies channel processing before mic+desktop sum in `CaptureSession`
- Live app path: `CaptureSessionFactory.Create` always builds both WASAPI sources. A missing physical mic or desktop device still faults capture (`DeviceLost` → `PrivacyOff()`); the session does not keep streaming on the remaining physical device
- `MixLoop` wait-for-present-source applies to single-source / null-source sessions (tests and constructed sessions), so an absent source does not pad empty carry into a silence flood
- Shared mixer instance via `StreamService.Mixer` so controls work during a live session
- Privacy off / stop still flushes queues and resets meters; level, mute, and monitor marks stay put
- Default device pickers unchanged (`Default microphone` / `Default desktop audio`)
- Slim `AudioMixerStripPanel` under the mic/desktop pickers in Basic settings (not a new workspace)
- Honesty labels: multi-source routing later; Monitor is a mark only; meters stay at zero until capture is processing audio and drop back to zero when chunks stop
- Channel processing is locked so UI level/mute changes and privacy meter reset do not race the mix thread

## Explicit honesty / deferrals
- **Multi-source routing** — mic + desktop only; per-layout / per-source buses wait for later (3.x-richer graphs)
- **Monitoring playback** — the checkbox reads **Monitor (mark only)** and stores a per-source mark. Headphone and speaker playback is **not wired** in this build, so checking it does not play audio locally. Live soak remains PulseCast Dev evidence after a playback path exists
- **Level meters** — show processed capture peaks; they start at zero, stay at zero when no session is running, and drop back to zero when chunks stop arriving. They are not a simulated hardware loopback
- **Deep VST / filter latency compensation** — Milestone 4.2 (`feat/m42-audio-sync`)
- Live Dell soak, real microphone, real WASAPI desktop loopback, and real headphone monitoring — **NOT RUN** (Dev ownership)

## Acceptance matrix

| Criterion | Status | Evidence |
| --- | --- | --- |
| Plain Mic / Desktop names | **PASS** (unit) | `AudioMixerTests`, MainForm strip labels |
| Level + mute during session path | **PASS** (unit) | process + CaptureSession mixed-quantum tests |
| Optional monitoring control | **PASS** (unit) / playback **NOT WIRED** | defaults off; **Monitor (mark only)** label + honesty + AccessibleDescription |
| Filters off until asked | **PASS** (unit) | noise / EQ / compressor tests |
| At least one useful filter | **PASS** (unit) | Reduce noise gate |
| Default-device policy kept | **PASS** | unchanged WASAPI resolvers |
| Privacy / stop flush | **PASS** (unit) | meters reset + queue flush; controls persist |
| Meter idle drop | **PASS** (unit) | `PeakLevel` returns to 0 after chunks stop |
| Multi-source routing | **DEFERRED** | honesty string |
| Live soak / Dell / physical audio hardware | **NOT RUN** | Dev ownership |

## How to run unit tests
```powershell
dotnet test .\tests\PulseCast.App.Tests\PulseCast.App.Tests.csproj -c Release
dotnet test .\tests\PulseCast.AvSkew.Tests\PulseCast.AvSkew.Tests.csproj -c Release
```
