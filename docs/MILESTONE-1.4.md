# Milestone 1.4 — Direct3D composition and validated hardware encoding

Tracked by GitLab issue **#6**.

## Goal
Instrumented composition path with explainable encoder selection (plan.md).

## Scope delivered
- `D3D11FrameCompositor` — scale / crop / letterbox onto a fixed even-dimension encoder canvas after WGC D3D11→CPU readback
- Honest bridge path label: `cpu-bgra-after-d3d11-readback` (no zero-copy / GPU-resident encode claim)
- `PipelineTelemetry` — per-frame compose/pipeline latency samples + estimated publish FPS alongside `CopyAccounting` (`v_pub` / `v_drop` / `a_pub` / `a_drop`)
- On stop, telemetry JSON is written to `%LOCALAPPDATA%\PulseCast\telemetry\pipeline-last.json` (also surfaced in `LastCaptureBridgeSummary` as `telemetry_json=…`) for Dev P95 ≤ 150 ms and drops ≤ 1% checks
- `EncoderSelectionPolicy` — Auto prefers NVENC → QSV → AMF → x264; blank/unknown saved encoder → x264 (not Auto); manual HW fails closed or falls back only when `libx264` is Available; UI uses `AdvertisedLabels` after a runtime probe
- `StreamService` probes FFmpeg `-encoders` **and** a short lavfi runtime encode before launch; HW launch failures auto-fallback to libx264 when allowed; records `LastEncoderSelection`
- Validator / UI accept **Auto**

## Explicit deferrals
- **Camera overlay** — deferred; composition geometry is display/window only in this pass (position/resize/privacy for a camera layer needs a separate source + picker contract)
- Native texture submission into vendor encoder SDKs (still FFmpeg child + CPU pipes)
- Vendor-hardware encode/decode soak on real GPUs — **NOT RUN** until interactive evidence on #6

## Acceptance matrix

| Criterion | Status | Evidence |
| --- | --- | --- |
| Geometry unit tests (letterbox / crop / scale) | **PASS** (local) | `BgraScalerCompositionTests` |
| Encoder Auto / fallback / advertise policy | **PASS** (local) | `EncoderSelectionPolicyTests` |
| Local Release `dotnet test` | **PASS** (92 App + 12 AvSkew) | 2026-12-08 America/Chicago on tip `6e6b02d` |
| Windows CI on 1.4 MR tip | pending pipeline | GitLab !14 / tip `6e6b02d` |
| Real-device NVENC/QSV/AMF encode evidence | **NOT RUN** | Needs vendor GPU + driver |
| Camera overlay positioned/resized/disabled | **DEFERRED** | Documented here; roadmap still defers until source/picker contract |
| Performance targets (FPS±1%, P95≤150 ms, drops≤1%) | **NOT RUN** | Predeclared only; no Dell soak this pass |

## Predeclared performance targets (unchanged from plan.md)
- Output FPS within 1% of configured
- P95 pipeline latency ≤ 150 ms
- Per-stage drops ≤ 1%
- Video queue capacity ≤ 3; audio buffer ≤ 200 ms

## How to run unit tests
```powershell
dotnet test .\tests\PulseCast.App.Tests\PulseCast.App.Tests.csproj -c Release
```
