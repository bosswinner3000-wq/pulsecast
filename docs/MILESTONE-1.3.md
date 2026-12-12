# Milestone 1.3 — Windows display/window capture and audio

Tracked by GitLab issue **#5**.

## Goal
Publish selected real Windows content with synchronized microphone and desktop audio.

## Scope delivered
- WGC capability probe (`GraphicsCaptureSession.IsSupported`)
- Interactive `GraphicsCapturePicker` with explicit **Selected / Canceled / Denied / Unsupported** outcomes
- WASAPI microphone + render-loopback enumeration with **explicit default policy** (`@default/mic`, `@default/loopback` → console-role default, else first active)
- Timestamped `VideoFrameSample` / `AudioChunkSample`, bounded queues (video capacity 3, audio 32), generation IDs
- Resize / zero-size(minimize) skip / source-closure flush basics
- **CPU named-pipe bridge** into existing `StreamService` / FFmpeg (`rawvideo` BGRA + `s16le`) with honest `CopyAccounting` (no zero-copy claim)
- Immediate **Privacy off** flush on capture queues + stop admit
- Device-loss signaling on WASAPI sources; WGC item `Closed` handling
- Synthetic lavfi path retained as default input kind (1.2 compatibility)

## Explicit non-goals (1.4+)
- D3D composition / camera overlay
- Vendor HW encode texture submission optimization beyond publishing captured CPU frames
- Claiming GPU residency or zero-copy

## Bridge contract
```
WGC texture → staging readback (gpu→cpu bytes)
WASAPI PCM → s16 stereo resample/mix (cpu-fmt bytes)
Bounded queues → named pipes → FFmpeg rawvideo/s16le → H.264/AAC/FLV
```

## Acceptance matrix

| Criterion | Status | Evidence |
| --- | --- | --- |
| Deterministic queue / privacy / generation / mix / command-builder unit tests | **PASS** (run locally + CI) | `dotnet test` on `PulseCast.App.Tests` |
| WGC capability probe does not throw | **PASS** | `WgcCapabilityTests` |
| Selected display/window decoded at receiver | **NOT RUN** | Requires interactive picker + private RTMP receiver on authorized Windows session |
| ≥10 native WGC/WASAPI lifecycle cycles, zero orphan | **NOT RUN** | Interactive hardware session |
| 60-minute mic+loopback sync soak (skew ≤50 ms after ≤5 s settle; Δskew ≤33 ms) | **NOT RUN** | Interactive soak + flash/click instrumentation |
| Multi-monitor / DPI / lock / sleep-resume matrix | **NOT RUN** | Interactive hardware |
| Denied / canceled picker handling | **PASS** (code path) / **NOT RUN** (manual UX proof) | `WgcSourcePicker` outcomes; manual click cancel deferred |
| Privacy-off flushes stale frames | **PASS** (unit) / **NOT RUN** (receiver proof) | `CaptureQueuePrivacyTests` |
| Windows CI build + unit tests | **PASS** on first feat SHA `fd9bc5a` (pipeline 3155027341); tip SHAs after Duo fixes currently **BLOCKED** by empty-log SaaS jobs (not compile failures) | !13 / #5 |

## Predeclared sync bound (unchanged from plan.md)
- Absolute A/V skew ≤ **50 ms** after ≤ **5 s** settling
- Initial→final skew change (drift) ≤ **33 ms** (one frame @ 30 fps; matches analyzer ~33.3 ms video step)
- Measure decoded flash/click alignment ≥ once per minute when soak runs

## How to run unit tests
```powershell
dotnet test .\tests\PulseCast.App.Tests\PulseCast.App.Tests.csproj -c Release
```

## Hardware follow-up (operator)
1. Start MediaMTX (or other private RTMP receiver).
2. Launch PulseCast → Input = Windows Capture → Pick display/window → select mic/desktop defaults → Start.
3. Confirm decoded frames + audio at receiver; exercise Privacy off; Stop/Start ≥10 cycles.
4. Optional: 60-minute soak with flash/click skew log; post results on #5.
