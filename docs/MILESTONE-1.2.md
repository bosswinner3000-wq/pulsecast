# Milestone 1.2

Functional FFmpeg synthetic-source RTMP streaming (tracked with issue #2 / #4 as applicable).

## Goal
Publish real, receiver-verified synthetic video/audio with safe process ownership.

## Scope
- FFmpeg discovery: configured path → app-local → PATH
- Version and encoder probes with deadlines / bounded output
- Synthetic lavfi inputs (`testsrc2` + tone), H.264/AAC/FLV via `ArgumentList`
- Concurrent stdout/stderr drain and `-progress pipe:1` parsing
- Serialized Start/Stop, generation IDs, cancellation, unexpected exits
- Graceful stdin `q`, forced process-tree kill, drain budget, disposal
- No Windows capture; no broad reconnect subsystem (1.3 / 1.5)

## FFmpeg discovery and trust policy
PulseCast **never downloads** FFmpeg. Operators must supply a trusted binary.

**Resolution order** (`FfmpegLocator`):
1. Absolute/configured `FfmpegPath` when the file exists
2. `ffmpeg.exe` / `ffmpeg` next to the application base directory
3. Matching name on `PATH`

**Trust expectations:**
- Prefer an app-local copy you intentionally placed and reviewed
- Probe version/encoders with bounded timeouts before relying on a binary (`FfmpegProbe`)
- Record version line and encoder IDs in acceptance evidence; do not claim an encoder that probing did not list
- License/redistribution obligations remain the operator’s responsibility until a reviewed bundled build ships
- OS process listings can still expose RTMP destinations/arguments to permitted local observers; `ArgumentList` prevents shell interpretation, not OS command-line disclosure

## Lifecycle deadlines (defaults)
- Graceful `q`: 5 seconds
- Forced tree-kill wait: 5 seconds
- Final drain: 2 seconds

## Acceptance
| Criterion | Status |
| --- | --- |
| ≥30 uninterrupted receiver-observed minutes of synthetic RTMP A/V | **PASS** (2026-12-04; main `7e56f98`) — see soak note on attach lag |
| ≥20 Start/Stop cycles including forced-stop; zero owned orphans | **PASS** (20/20; 4 forced-stop paths; 0 orphan ffmpeg PIDs) |
| Meaningful Failed / Running / Stopped UI states | **PASS** (service + UI wiring from 1.1; progress surfaced on service) |
| RTMPS certificate-verified receiver test | **PASS (operator FFmpeg path)** — product does not yet emit TLS verify flags |
| Discovery / probe / progress / cleanup unit tests | **PASS** (CI on !10 / main) |

## Evidence summary (local operator, 2026-12-04)
Delivered SHA: `7e56f98` (merge of !10). FFmpeg `9.0.2-full_build` (Gyan). Receiver: MediaMTX `1.22.1` (`readTimeout`/`writeTimeout` 60s for long sessions).

### Receiver soak (≥30 min)
- **StreamService path:** harness `soak --minutes 30` stayed `Running` ~30.03 min (last progress out_time `00:29:51`). MediaMTX reported the path online for the full publish. A separate FFmpeg pull observer attached after the path was live and decoded H.264 + AAC continuously until unpublish (**~29:46** wall) — the ~14s shortfall vs 30:00 is observer attach/detach lag, not a mid-soak gap.
- **CLI-equivalent path:** same `FfmpegCommandBuilder` lavfi/x264/AAC settings with `-nostdin` → publisher `progress=end` at `00:30:00`; observer continuous decode **~29:55** (same attach-lag pattern).
- Settings: `testsrc2` 1280×720@30, `libx264` veryfast 2500k, sine→AAC 128k stereo, `rtmp://127.0.0.1:1935/live` + artificial key.

### Start/Stop cycles (≥20) + orphan audit
- Harness `cycles`: **20/20** (`graceful-stop-ok` ×16, `forced-stop-ok` ×4).
- Orphan ffmpeg PIDs after matrix: **none**.
- Handle samples stayed bounded (min 290 / max 326 / final 320 on harness process).

### RTMPS certificate-verified
- Separate operator gate (not driven by `StreamService` / `FfmpegCommandBuilder`): MediaMTX `rtmpEncryption: optional` on `:1936` with a self-signed cert.
- Publisher/observer used FFmpeg TLS options `-tls_verify 1 -ca_file <ca> -verifyhost localhost` against `rtmps://localhost:1936/...`.
- Positive: H.264 + AAC observed over RTMPS (~20s).
- Negative control: verify with non-CA material **failed** as expected.
- **Product gap:** PulseCast does not currently add `-tls_verify` / `-ca_file` to its argument list for `rtmps://` destinations. This PASS proves the trusted FFmpeg binary + receiver can do cert-verified RTMPS; wiring those flags into the app remains follow-up work.

### Notes / honesty
- Default MediaMTX `readTimeout: 10s` aborted long StreamService publishes (`FFmpeg exited … -10053`); acceptance soak used 60s timeouts.
- Soak publisher for the CLI path used `-nostdin` (stdin `q` lifecycle covered by cycle matrix + unit tests).
- Evidence artifacts retained under local `.evidence/m12/` (not committed).

## Increments
1. Discovery + probes — **done** (!10)
2. Progress drain/parser + lifecycle hardening — **done** (!10)
3. Receiver soak / cycle / RTMPS evidence — **done** (this update)
