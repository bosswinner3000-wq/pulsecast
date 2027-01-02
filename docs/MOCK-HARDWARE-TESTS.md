# Mock hardware test suite

Windows CI can now run PulseCast's hardware-matrix checks with fakes. These tests live under `tests/PulseCast.App.Tests/` and are included in the normal `dotnet test` pass (`--blame-hang-timeout 30s`).

They exist so encoder selection, RTMPS launch arguments, overload handling, preview/receiver parity, overlays, and portrait compose can be checked without Colin's Dell laptop.

## What Windows CI verifies

| Check | Mock coverage | Evidence |
| --- | --- | --- |
| Milestone 1.5 encoder probe and Auto selection | Scripted `-version` / `-encoders` / `640x360` runtime probes for NVENC, QSV, AMF, and Windows, including runtime-probe failure fallback and launch-time hardware fallback to `h264_mf` | `MockHardwareEncoderMatrixTests` |
| Milestone 1.5 RTMPS ingest arguments | `rtmps://` launch args get `-tls_verify 1`, `-verifyhost`, optional `-ca_file`. Stream keys stay in the real FFmpeg argument list and are absent from `LaunchArgumentsRedacted` | `MockHardwareRtmpsRecordingTests` |
| Milestone 1.5 Save a copy | One encode via `-f tee` to FLV + MP4, parent directory creation, TLS on the FLV slave only | `MockHardwareRtmpsRecordingTests` |
| Milestone 1.5 disconnect recovery | Simulated RTMP abort (`-10053` on Windows) republishes and keeps the stream key out of diagnostics | `MockHardwareRtmpsRecordingTests` |
| Milestone 1.6 forced overload | Synthetic progress samples: 10-sample warm-up stays quiet, sustained `speed < 0.90x` warns once, step-down stops at the 500 kbps floor, healthy samples clear the warning | `MockHardwareOverloadSimulationTests` |
| Milestone 2.1 preview vs receiver | Patterned fake-capture frames are pixel-identical on the landscape preview slot and the capture pipe | `MockHardwarePreviewParityTests` |
| Milestone 2.2 overlays | Image and text layers change the same BGRA canvas the pipe and preview publish | `MockHardwareOverlayPortraitTests` |
| Milestone 2.3 portrait crop | `VerticalCanvas.SetCrop` changes portrait preview pixels and leaves the landscape pipe/preview unchanged | `MockHardwareOverlayPortraitTests` |
| Milestone 2.3 1080p30 compose timing | Isolated `VerticalCanvasCompositor` CPU time for 1920×1080 → 1080×1920 over a measured batch; mean and P95 ms/frame are printed as one CI log line. Landscape compose and landscape overlays are outside the timed window. | `MockHardwareOverlayPortraitTests.VerticalCompose_1080p30_LogsMeanAndP95Milliseconds` |

Existing unit tests still cover the same subsystems in isolation (`FfmpegProbeTests`, `EncoderSelectionPolicyTests`, `StreamHealthMonitorTests`, `CapturePipeBridgePreviewTests`, `VerticalCanvasCompositorTests`, and the fake capture pipeline tests). The mock hardware files are the Dell-matrix scenarios grouped for CI.

## What mocks intentionally cannot replace

These still need physical hardware / PulseCast Dev evidence:

- **Real NVENC / QSV / AMF silicon and drivers.** The suite scripts FFmpeg probe output and runtime-encode success/failure. It does not load NVIDIA, Intel, or AMD encode libraries, and it does not measure GPU encode latency or quality.
- **Physical Dell WGC display capture.** Fake video sources emit deterministic BGRA buffers. They do not exercise Windows Graphics Capture, monitor hot-plug, HDR, or DPI changes on the Dell panel.
- **Real webcam hardware.** Camera layers remain the documented stub/placeholder. There is no UVC device open, format negotiation, or camera privacy LED path.
- **Live remote RTMPS ingest.** Tests inspect launch arguments, TLS flags, redaction, and a simulated child-process disconnect. They do not complete a TLS handshake with Twitch, YouTube, or another remote ingest, and they do not prove packets arrived.
- **Dell forced-overload soak.** Overload detection is driven by synthetic `-progress` samples. It does not thermally load the Dell or prove a real encoder falls behind.
- **Hardware 1080p30 portrait budget.** The timing test logs isolated portrait-compose CPU cost on the CI runner. Shared-runner numbers are evidence of order-of-magnitude cost, not a Dell encode-thread SLA. The test does not fail on a slow mean/P95.

## How to run

```powershell
dotnet test .\tests\PulseCast.App.Tests\PulseCast.App.Tests.csproj -c Release --blame-hang --blame-hang-timeout 30s --logger "console;verbosity=normal"
```

The 1080p30 portrait-only timing line is written to `ITestOutputHelper` and to process stdout so Windows CI job logs keep the measured mean and P95 on passing runs. When `GITHUB_STEP_SUMMARY` is set, the same line is appended there.
