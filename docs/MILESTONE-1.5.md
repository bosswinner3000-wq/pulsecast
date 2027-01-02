# Milestone 1.5 — One-click Go live

## Goal
Hide the operator form behind a short first-run and a Basic / Advanced settings model so a new user can go live without opening Advanced.

## Scope (this branch)
- First-run guide: Your screen → Your mic → Platform → Go live
- Basic / Advanced with one Advanced toggle
- RTMPS TLS verify flags for `rtmps://` destinations (`-tls_verify`, optional `-ca_file`, `-verifyhost`)
- Reconnect: up to 3 automatic republishes after transient RTMP disconnects (with backoff). A thrown republish attempt does not skip the attempts still left; cancellation does.
- Local recording (“Save a copy”): one FFmpeg encode via the `tee` muxer (`-f tee`) to RTMP/RTMPS FLV and a local MP4. Codec options are not repeated per output.
- `-y` so an existing MP4 cannot hang FFmpeg on an overwrite prompt while stdin stays open for graceful `q`. `-nostdin` is still omitted.
- The recording file’s parent directory (including `Videos\PulseCast` on a fresh machine) is created before FFmpeg starts.
- Turning Save a copy off keeps the user’s custom recording path.
- Default encoder: **Auto** (not x264). Blank or unknown saved labels still normalize to x264; explicit Auto is preserved.
- Legacy `pulsecast.json` files that omit `Platform` infer the platform from `ServerUrl` instead of keeping the property initializer `Local test (MediaMTX)`.
- Platform presets: Twitch `rtmps://ingest.global-contribute.live-video.net/app`, YouTube `rtmps://a.rtmps.youtube.com/live2`. Local MediaMTX stays plain `rtmp://localhost/live` (that receiver does not terminate TLS). A pasted plain `rtmp://` URL in Custom/Advanced is still valid.
- Plain labels: Your screen, Your mic, Video quality, Go live
- Milestone 1.4 composition, telemetry, `640x360` hardware probe, and the hardware-fallback `_gate` fix are merged here. Start holds `_gate` during fallback bridge recreate (`RecreateCaptureBridgeUnderHeldGateAsync`). Republish recreates the bridge only when it does not already hold `_gate`. Encoder probes run outside `_gate` and a successful probe is cached for the process.

## Depends on
- 1.3 publish path
- 1.4 composition / encoder policy / telemetry (merged from `cursor/m14-review-fixes-b2f0` @ `34e4a3a2`)

## Honesty
- Local recording shares one FFmpeg process with publish (`onfail=abort` on both tee slaves). A recording failure stops publish, and the reverse. Independent record-during-outage is later.
- Changed since 1.5: every launch, reconnects included, writes a new file. See `LocalRecordingPaths.NewFilePath`.
- `+faststart` rewrites the MP4 when FFmpeg exits cleanly. A killed process can leave an unplayable file.
- Hardware encode and Dell soak matrices remain PulseCast Dev / evidence owners — build-only pass.
- The hardware probe timeout is still 12 seconds per encoder. Stop can run during that probe because `_gate` is not held. A successful probe is reused until the process exits, so a GPU that appears later is not seen until restart.
- Default window clipping: settings card AutoScroll + Shown nudge retained from the 1.3 layout fix.
- First-run `MarkFirstRunCompleted()` is caught so a failed preference write cannot take down the UI thread (`async void`).

## Encoder notes
- Runtime lavfi encode probe before HW is Available uses a `640x360` frame (not `64x64`); launch fallback to libx264 when soft encode is available
- Blank/unknown saved encoder → x264 (explicit Auto preserved)
- AdvertisedLabels wired into the encoder combo after the Shown probe
- AvSkew: relative luma/1 kHz detection + FlashBeep `--fullscreen`
