# FFmpeg and the Windows encoder

Colin chose an LGPL FFmpeg build on Jan 1, 2027, with `h264_mf` replacing `libx264`. FFmpeg is not bundled yet. Lookup is unchanged: configured path, then beside the app, then PATH. This page records technical behavior only and draws no legal conclusions.

## Encoder

The fallback encoder appears as **Windows** and uses `h264_mf` in its default software mode. Auto tries NVENC, QSV, AMF, then Windows. The same encoder handles a failed hardware launch, replay saving, and blank, unknown, or old `x264` settings. A pre-resolved `libx264` id is mapped to `h264_mf`.

`h264_mf` encodes in High profile, except WHIP, which keeps the Baseline default. Frames smaller than 64 pixels on a side are padded. Replay saving encodes at 4000 kbps and caps the frame rate at 120. The 10-sample overload warm-up is unchanged.

## Limits

- **Windows N and KN editions** ship without Media Foundation. Users need Microsoft's Media Feature Pack from Windows Settings, under Optional features, and a restart. Without it `h264_mf` cannot run. Auto can still use a working hardware encoder, but there is no fallback and replay saving fails. The probe runs a short test encode and shows this guidance before starting. Some FFmpeg builds may fail to start at all without Media Foundation. Behavior on a real N edition: NOT RUN.
- **Windows Server** may need the Media Foundation feature.
- **Low bitrates:** on a Windows Server 2022 VM, a 500 kbps request with the busy `testsrc2` pattern produced about 1.35 Mbps at 720p30 and 2.4 Mbps at 1080p30. The simpler `testsrc` pattern produced about 480 kbps. Other rate-control and scenario settings did not fix the overshoot. Click-only step-down still lowers the requested bitrate to a 500 kbps floor, but actual output may stay higher. Behavior on real screen content: NEEDS CONFIRMATION.
- **Frame rate:** `h264_mf` accepted 172 fps and rejected 200 fps in a local check.
- **Frame size:** `h264_mf` accepted sizes up to 8192x4320 in a local check.

## Open decisions for Colin

| Decision | Owner | Status |
| --- | --- | --- |
| Storage location for the custom FFmpeg build and its sources | Colin | Open |
| H.264 patent licensing review | Colin | Open |
