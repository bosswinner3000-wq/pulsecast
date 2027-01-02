# PulseCast Architecture

Capture -> Queue -> GPU Compositor -> Hardware Encoder -> Output (RTMP / RTMPS, SRT, WHIP, or local MP4)

`src/PulseCast.Core` holds `Capture`, `Services`, `Models`, and `Validation` with no UI toolkit dependency
(namespaces stay `PulseCast.App.*`). `src/PulseCast.App` holds the WinForms window and references it.
Hotkeys use the `HotkeyKey` enum, and the WinForms `UiThreadDispatcher` implements `IUiThreadDispatcher` for remote work.
`PreferencesSession` in Core owns preferences loading, saved-key handling, and first-run completion.
`StreamSessionController` owns start/stop, status, and health behavior and drives the window through `IStreamSessionView`.
`SessionCommandController` owns hotkey and remote commands, replay saving, and studio Take through `ISessionCommandView`.
`RemoteHost` starts and stops the opt-in local remote listener and sends its calls through an `IUiThreadDispatcher`.
`CameraLayoutController` owns camera and mode choices, Use my phone, phone rebinding, layout choice, and studio staging.
`SavedLayouts` restores and autosaves that state in `pulsecast-layouts.json` under `AppDataPaths.DataDirectory`.

Milestone 5.1 wires SRT, WHIP, and Save a copy / Record to this PC in the publisher path.
WHIP uses https:// endpoints, `-authorization` for an optional Bearer token, and `-bf 0`.
Milestone 5.2 adds Also send to: landscape → primary destination, vertical canvas → second destination,
with per-destination status/reconnect. The same WHIP / SRT / RTMP / tee rules apply to both lanes.
Record to this PC on the second destination writes the vertical canvas to its own MP4 (`VerticalRecording`).
Live dual receiver proof remains outstanding soak evidence. Unit tests cover publisher args, validation,
and secret redaction; live dual ingest is deferred.
Milestone 5.3 adds an optional replay buffer, an in-process virtual camera slot, optional studio
preview/program with Take, and Advanced window-focus hotkeys. Replay stores JPEG frames for the
configured seconds or a 128 MiB cap, then muxes a playable MP4 through FFmpeg on Save Replay.
Virtual camera Stop/Dispose clears the slot; studio privacy cover hides program frames and Privacy
flushes the replay buffer. `StreamSessionController.TurnPrivacyOff` then ends the session through the normal stop. Take cuts by default; Fade is a fixed half-second crossfade from the last shown frame in `CapturePipeBridge` (`TimedFade`), cancelled at once by privacy off. OS virtual-cam driver
install, other-app pickup, OS-global hotkey contention, and live encoder soak are not claimed proven green.
Milestone 5.4 adds an opt-in local PulseCast Remote page and listener. The server stays off until
PulseCast Remote is started, pairing codes are random and time-limited, and control/state endpoints
require the pairing code. Remote commands and status reads are marshaled onto the WinForms UI thread.
Failed pairing attempts lock out only the offending client IP, and the listener enforces a read
deadline and a concurrent connection cap. The remote stays on HTTP; real-phone LAN proof is still pending.
The browser phone camera has its own opt-in HTTPS listener (`PhoneCameraServer`, port 8788) bound to one
private IPv4 address. `LocalHttpsCertificate` creates a self-signed certificate on the PC and stores it as
DPAPI CurrentUser ciphertext. The pairing code is exchanged for a session token, and the page posts JPEG
frames that `PhoneCameraFeed` decodes into the normal camera pump. The page also posts mono PCM from the
phone's microphone. `PhoneAvSync` releases both on one timeline from the phone's capture timestamps, and
`AudioMixPipeline` mixes the audio through the `AudioMixer.Phone` channel.
Milestone 5.5 polishes first-run, session copy, and the Remote/phone pages. Stream keys stay out of
`pulsecast.json`. Optional Save key for reuse (off by default) stores keys only as Windows DPAPI
CurrentUser ciphertext beside the preferences file.
`AppDataPaths` keeps both beside the executable unless `pulsecast.installed` is present there;
installed builds use `%LOCALAPPDATA%\PulseCast\data`, created once with a copy of any earlier files.
The Velopack installer (`scripts/Build-Installer.ps1`) ships that marker and installs to `%LOCALAPPDATA%\PulseCastApp`.
Remote Go live, Stop, and Save replay start on the UI thread; the router then waits briefly off
that thread and reports the outcome, or 202 while the command is still running.
Live camera capture (PR #22) opens Windows Media Foundation BGRA frames through an
asynchronous source reader. Device listing uses only MF symbolic links; mode probing is
cached on a background worker and skips cameras that are already capturing. Privacy off releases the
camera. CI keeps `PULSECAST_CAMERA_BACKEND=sim`.
Screen capture holds the newest frame (`DeferredFrameReadback`); the pipe bridge reads back and composes
at most one frame per output slot. Overlays are repainted on every slot, and missed slots are filled
by repeating the latest frame (at most 1 second per catch-up). `StreamHealthMonitor` scores a rolling
3-second window and does not count those repeats as real frames.
The pipeline bridge to FFmpeg remains CPU named
pipes.

Auto selects NVENC, QSV, AMF, then the Windows Media Foundation encoder (`h264_mf`). Replay saving
reuses the stream's hardware encoder and falls back to `h264_mf`. Installed builds carry a verified FFmpeg in `ffmpeg\` beside the app. See `docs/FFMPEG.md`.

Update safety lives in Core (`StagedUpdateCheck`, `UpdateRollbackStore`, `SafeMode`, `CompatibilityPolicy`), with the first-party extension API in `Extensions/`; see `docs/MILESTONE-6.2.md`.
