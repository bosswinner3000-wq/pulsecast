# Milestone 1.5 — One-click Go live

## Goal
Hide the operator form behind a short first-run and a Basic / Advanced settings model so a new user can go live without opening Advanced.

## Scope (this branch)
- First-run guide: Your screen → Your mic → Platform → Go live
- Basic / Advanced with one Advanced toggle
- RTMPS TLS verify flags for `rtmps://` destinations (`-tls_verify`, optional `-ca_file`, `-verifyhost`)
- Reconnect: up to 3 automatic republishes after transient RTMP disconnects (with backoff)
- Local recording: optional second MP4 output (“Save a copy”)
- Default encoder: **Auto** (capability policy from 1.4, ported without D3D composition)
- Plain labels: Your screen, Your mic, Video quality, Go live

## Depends on
- 1.3 publish path (on `main`)
- Auto encoder policy: included here as `EncoderSelectionPolicy` (does **not** require !14 D3D merge)
- Full 1.4 composition / telemetry / camera: still on `feat/m14-d3d-composition-encoders` (!14)

## Honesty
- Local recording currently shares one FFmpeg process with publish (coupled failure). Independent record-during-outage is later.
- Hardware encode and Dell soak matrices remain PulseCast Dev / evidence owners — build-only pass.
- Default window clipping: settings card AutoScroll + Shown nudge retained from 1.3 layout fix.

## Duo fix round (Auto encoder)
- Runtime lavfi encode probe before HW is Available; launch fallback to libx264 when soft.Available
- Blank/unknown saved encoder ? x264 (explicit Auto preserved)
- AdvertisedLabels wired into encoder combo after Shown probe
- AvSkew: relative luma/1 kHz detection + FlashBeep `--fullscreen`
