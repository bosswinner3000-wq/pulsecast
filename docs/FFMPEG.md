# FFmpeg and the Windows encoder

Colin chose an LGPL FFmpeg build on Jan 1, 2027, with `h264_mf` replacing `libx264`. This page records technical behavior only and draws no legal conclusions.

## Lookup order

`FfmpegLocator` resolves FFmpeg in this order. The app never downloads FFmpeg.

1. An explicit path set through `StreamService.FfmpegPath`. A missing path fails.
2. The bundle in `ffmpeg\` beside `PulseCast.App.exe`.
3. `ffmpeg.exe` beside the app (developer builds).
4. PATH (developer builds).

When the `ffmpeg\` folder exists, it is the only source for the default lookup. `ffmpeg-bundle.json` in that folder must declare `"license": "LGPL"` and list the SHA-256 of `ffmpeg.exe` and every DLL. A missing or invalid manifest, a hash mismatch, or an unlisted DLL stops lookup, and the app asks the user to reinstall. The hashes catch damage and swapped files. They are not a code signature.

## Packaging

`scripts/Build-Installer.ps1` runs `scripts/Add-FfmpegBundle.ps1`, which:

1. Downloads the archive pinned in `scripts/ffmpeg-bundle.json` over HTTPS into the ignored `.work/ffmpeg-cache`.
2. Checks the archive and each file against its pinned SHA-256 before running anything.
3. Rejects a build with `--enable-gpl` or `--enable-nonfree`, or one whose `-L` output does not name the LGPL.
4. Requires the encoders, muxers, demuxers, protocols, and filters listed in the config. `h264_nvenc`, `h264_qsv`, and `h264_amf` only warn.
5. Writes `ffmpeg\` into the publish folder with `LICENSE.txt`, `COPYING.GPLv3.txt`, and a generated `FFMPEG-NOTICE.txt`.

The bundle is part of the Velopack package, so each update replaces it along with the app. No binary is stored in git. `scripts/Test-Installer.ps1` checks the installed files.

The pinned build is BtbN `n9.1-70-g8012bd6348` (`win64-lgpl-shared-9.1`). BtbN keeps month-end builds for two years, so this pin must be refreshed or mirrored before it expires.

## Encoder

The fallback encoder appears as **Windows** and uses `h264_mf` in its default software mode. Auto tries NVENC, QSV, AMF, then Windows. The same encoder handles a failed hardware launch, replay saving, and blank, unknown, or old `x264` settings. A pre-resolved `libx264` id is mapped to `h264_mf`.

Replay saving encodes at 4000 kbps, caps the frame rate at 120, and pads frames smaller than 64 pixels. The 10-sample overload warm-up is unchanged.

## Limits

- **Windows N and KN editions** ship without Media Foundation. Users need Microsoft's Media Feature Pack from Windows Settings, under Optional features, and a restart. Without it `h264_mf` cannot run. Auto can still use a working hardware encoder, but there is no fallback and replay saving fails. The probe runs a short test encode and shows this guidance before starting. Some FFmpeg builds may fail to start at all without Media Foundation. Behavior on a real N edition: NOT RUN.
- **Windows Server** may need the Media Foundation feature.
- **Low bitrates:** on a Windows Server 2022 VM, a 500 kbps request with the busy `testsrc2` pattern produced about 1.35 Mbps at 720p30 and 2.4 Mbps at 1080p30. The simpler `testsrc` pattern produced about 480 kbps. Other rate-control and scenario settings did not fix the overshoot. Click-only step-down still lowers the requested bitrate to a 500 kbps floor, but actual output may stay higher. Behavior on real screen content: NEEDS CONFIRMATION.
- **Frame rate:** `h264_mf` accepted 172 fps and rejected 200 fps in a local check.

## Open decisions for Colin

| Decision | Owner | Status |
| --- | --- | --- |
| Confirm the FFmpeg binary source and whether to mirror it | Colin | Open |
| How to provide corresponding source, including bundled dependencies | Colin | Open |
| Notices for third-party libraries inside the build, and any in-app notice | Colin | Open |
| H.264 patent licensing review | Colin | Open |
