# Milestone 1.6 — Steady under load

## Goal
Detect dropped frames / encoder overload while live, show one plain status line with the next step, offer a one-click Video quality step-down (never silent), and keep a short post-stream summary (keys/destinations redacted).

## Scope (this branch)
- `StreamHealthMonitor` on FFmpeg `-progress` snapshots (fps / speed / `drop_frames`)
- Predeclared thresholds: FPS &lt; 85% of target for 3 samples, or speed &lt; 0.90; `drop_frames` delta ≥ 30
- UI: health line + **Lower video quality** button (explicit click only)
- Post-stream summary on Stop/Fail via `LastPostStreamSummary`

## Depends on
- **1.5 settings / Go live** — this branch is based on `feat/m15-one-click-go-live` (`ac77194`) so Video quality + session UI exist for step-down
- **1.4 PipelineTelemetry** — **not** required for this build; richer copy/latency/drop telemetry can replace or augment progress heuristics after !14 merges
- Prefer-main note: basing on bare `main` would omit the 1.5 Basic/Advanced + Go live surface the roadmap lists as a 1.6 dependency

## Honesty
- Step-down updates the in-app bitrate and active session config for the **next** republish/Go live; it does not rewrite live FFmpeg `-b:v` mid-encode
- Forced overload evidence on Dell — NOT RUN (build-only)
- Thresholds are predeclared above; tune only with measured evidence later

## Duo fix round (Auto encoder + AvSkew)
- Same Auto-encoder runtime probe / soft.Available / blank?x264 / AdvertisedLabels as 1.5
- AvSkew relative flash/beep detection + FlashBeep `--fullscreen` (shared tooling)
