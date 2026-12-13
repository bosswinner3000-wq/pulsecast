# Milestone 1.4 — Direct3D composition and validated hardware encoding

Tracked by GitLab issue **#6**.

## Goal
Instrumented composition path with explainable encoder selection (plan.md).

## Scope delivered
- `D3D11FrameCompositor` — scale / crop / letterbox onto a fixed even-dimension encoder canvas after WGC D3D11→CPU readback
- Honest bridge path label: `cpu-bgra-after-d3d11-readback` (no zero-copy / GPU-resident encode claim)
- `PipelineTelemetry` — per-frame compose/pipeline latency samples + estimated publish FPS alongside `CopyAccounting` (`v_pub` / `v_drop` / `a_pub` / `a_drop`)
- On stop, telemetry JSON is written to `%LOCALAPPDATA%\PulseCast\telemetry\pipeline-last.json` (also surfaced in `LastCaptureBridgeSummary` as `telemetry_json=…`) when the session has compose or pipeline samples. An empty or failed session with no samples returns no path and leaves the previous file in place. Paced repeats of a static frame do not accumulate hold time into `pipeline_ms_p95` (gate: P95 ≤ 150 ms, drops ≤ 1%)
- `EncoderSelectionPolicy` — Auto prefers NVENC → QSV → AMF → x264; blank/unknown saved encoder → x264 (not Auto); manual HW fails closed or falls back only when `libx264` is Available; UI uses `AdvertisedLabels` after a runtime probe
- `StreamService` probes FFmpeg `-encoders` **and** a short lavfi runtime encode (`640x360`) before launch; HW launch failures auto-fallback to libx264 when allowed, including Windows Capture bridge recreate while start already holds the session gate; records `LastEncoderSelection`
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
| Local Release `dotnet test` | Run on Windows | `dotnet test` Release for `tests/PulseCast.App.Tests` and `tests/PulseCast.AvSkew.Tests` |
| Windows CI | **CONFIGURED** | GitHub Actions `windows-build` on `windows-latest`: push and pull_request to `main` and `feat/**`, plus `workflow_dispatch`; build, `dotnet test` (App and AvSkew), publish |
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
dotnet test .\tests\PulseCast.AvSkew.Tests\PulseCast.AvSkew.Tests.csproj -c Release
```
