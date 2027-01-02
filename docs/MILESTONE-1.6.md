# Milestone 1.6 — Steady under load

## Goal
Detect dropped frames / encoder overload while live, show one plain status line with the next step, offer a one-click Video quality step-down (never silent), and keep a short post-stream summary (keys/destinations redacted).

## Scope (this branch)
- `StreamHealthMonitor` on FFmpeg `-progress` snapshots (fps / speed / `drop_frames`)
- Jan 2, 2027: while output keeps real time, repeated frames warn below 70% new frames for 20 samples or below 50% for 3, and clear at 80% for 10 samples. See `docs/PROGRESS.md`.
- Predeclared thresholds: FPS &lt; 85% of target for 3 samples, or speed &lt; 0.90; `drop_frames` delta ≥ 30
- `drop_frames=0` (or any delta below that threshold) does not suppress fps/speed overload
- Warm-up: the first 10 progress samples (~5 s at FFmpeg's 0.5 s cadence) after start and after reconnect are ignored for fps/speed and drop deltas. A healthy 720p `libx264 -preset veryfast` ramp stays under 0.90x for nine samples (`fps=0.00 speed=0.133x` through `fps=27.55 speed=0.904x`) and must not warn. Those samples still set the `drop_frames` baseline. Sustained overload after the window still warns. `fps=0` with `speed=N/A` after the window counts as overload
- `HealthChanged` fires only when the warning is raised, replaced, or cleared. The same warning is not repeated on every progress sample
- An active warning clears after 3 healthy samples
- Reconnect (`RepublishAfterDisconnectAsync`) resets streak, drop baseline, and warm-up. The event log is kept for the post-stream summary
- UI: health line + **Lower video quality** button (explicit click only). The overload line is cleared on Stopped, Failed, and Starting, and when the warning clears
- Step-down at the 500 kbps floor does not log a no-op `from 500 kbps to 500 kbps`
- A real step-down is written to `pulsecast.json` immediately, so closing the app without another Go live keeps it. The stream key is still omitted
- Post-stream summary on Stop/Fail via `LastPostStreamSummary`
- Shared monitor state is locked for stdout drain, the step-down click, and the post-stream summary
- Milestone 1.4 hardware-fallback `_gate` fix and the `640x360` encoder probe stay in force. Start holds `_gate` across fallback bridge recreate (`RecreateCaptureBridgeUnderHeldGateAsync`). Republish recreates the bridge only when it does not already hold `_gate`

## Depends on
- Milestone 1.5 Go live / Basic settings, including review fixes `77892219` on `cursor/m15-review-fixes-1fd8`
- Milestone 1.4 composition, telemetry, `640x360` probe, and the hardware-fallback `_gate` fix (`34e4a3a2`), merged through that 1.5 branch
- `docs/MILESTONE-1.3.md` keeps the heading `Predeclared sync bound (drift limit 33 ms)`

## Honesty
- Step-down updates the saved bitrate and the active session config for the **next** republish or Go live. It does not rewrite live FFmpeg `-b:v` mid-encode
- Overload detection uses FFmpeg `-progress` heuristics. It does not read PipelineTelemetry percentiles
- Forced overload evidence on Dell — NOT RUN (build-only)
- Thresholds above are predeclared. Tune them only with measured evidence later

## Encoder notes (from 1.4 / 1.5)
- Runtime lavfi encode probe uses a `640x360` frame (not `64x64`); launch falls back to libx264 when soft encode is available
- Blank or unknown saved encoder → x264 (explicit Auto is preserved)
- AdvertisedLabels are wired into the encoder combo after the Shown probe
- AvSkew: relative luma/1 kHz detection + FlashBeep `--fullscreen`
