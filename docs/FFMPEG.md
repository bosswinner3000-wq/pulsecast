# FFmpeg and the Windows encoder

Colin chose an LGPL FFmpeg build on Jan 1, 2027, with `h264_mf` replacing `libx264`. This page records technical behavior only and draws no legal conclusions.

## Encoder

The fallback encoder appears as **Windows** and uses `h264_mf` in its default software mode. Auto tries NVENC, QSV, AMF, then Windows. The same encoder handles a failed hardware launch, replay saving when no hardware encoder is in use or it fails, and blank, unknown, or old `x264` settings. A pre-resolved `libx264` id is mapped to `h264_mf`.

`h264_mf` encodes in High profile, except WHIP, which keeps the Baseline default. Frames smaller than 64 pixels on a side are padded. Replay saving encodes at 4000 kbps and caps the frame rate at 120. It first tries the hardware encoder the stream resolved, for frames at least 320x256, and retries with `h264_mf` if that fails or hangs. The replay FFmpeg runs at below-normal priority and stops if the buffer is cleared. The 10-sample overload warm-up is unchanged.

## Limits

- **Windows N and KN editions** ship without Media Foundation. Users need Microsoft's Media Feature Pack from Windows Settings, under Optional features, and a restart. Without it `h264_mf` cannot run. Auto can still use a working hardware encoder, but there is no fallback, and replay saving works only through that hardware encoder. The probe runs a short test encode and shows this guidance before starting. Some FFmpeg builds may fail to start at all without Media Foundation. Behavior on a real N edition: NOT RUN.
- **Windows Server** may need the Media Foundation feature.
- **Low bitrates:** on a Windows Server 2022 VM, a 500 kbps request with the busy `testsrc2` pattern produced about 1.35 Mbps at 720p30 and 2.4 Mbps at 1080p30. The simpler `testsrc` pattern produced about 480 kbps. Other rate-control and scenario settings did not fix the overshoot. Click-only step-down still lowers the requested bitrate to a 500 kbps floor, but actual output may stay higher. Behavior on real screen content: NEEDS CONFIRMATION.
- **Frame rate:** `h264_mf` accepted 172 fps and rejected 200 fps in a local check.
- **Frame size:** `h264_mf` accepted sizes up to 8192x4320 in a local check.

## Custom build

`scripts/ffmpeg/build-ffmpeg.sh` cross-builds one static `ffmpeg.exe` on Ubuntu 26.04. The `PulseCast FFmpeg Build` workflow runs it and checks the result under Wine. It uploads nothing.

`src/PulseCast.Core/Licenses/ffmpeg-components.json` pins every input by SHA-256:

| Component | Purpose |
| --- | --- |
| FFmpeg 9.0.2 | Encoding and output |
| Opus | Audio for WHIP |
| SRT | SRT output |
| OpenSSL | SRT encryption and DTLS for WHIP. RTMPS and HTTPS use Windows SChannel and its certificate store |
| nv-codec-headers, Intel VPL, AMD AMF headers | NVENC, QSV, and AMF |

The script downloads all inputs into the source archive and builds only from those copies. The archive also holds the script, the pins, and the toolchain versions. `bash build-ffmpeg.sh OUT .` inside an unpacked archive rebuilds without downloads. The build uses `--enable-version3` (LGPLv3) because OpenSSL 3 is Apache-2.0 licensed. Compiler runtime libraries come from Ubuntu packages; their notices are copied into the bundle, and their sources are not archived.

### DTLS for WHIP

In `9.0.2-pulsecast1`, WHIP used FFmpeg's SChannel DTLS backend and could not connect. That backend treats a STUN packet that arrives during the handshake as DTLS and fails with `0x80090331`. It also never negotiates the `use_srtp` extension that WebRTC receivers require, and its handshake has no timeout. The same limits affect receivers other than MediaMTX.

From `9.0.2-pulsecast2`, the build script edits FFmpeg so that OpenSSL handles DTLS and SChannel keeps handling TLS. The edits are in `scripts/ffmpeg/build-ffmpeg.sh`, which the source archive carries. OpenSSL is built with `no-autoload-config`, and DTLS skips default CA paths and non-DTLS packets. Upstream FFmpeg 9.0.2 stores the fingerprint from the SDP answer without checking it. This build requires a SHA-256 fingerprint there and ends the connection before sending media unless the receiver's DTLS certificate matches it.

To update an input, change its pin and notice, raise the `build` suffix, and update `scripts/ffmpeg-release.json`.

## Bundling and releases

`scripts/Build-Installer.ps1` calls `scripts/Add-BundledFfmpeg.ps1`, which fetches the binary and source archives pinned in `scripts/ffmpeg-release.json`. It checks hashes, confirms every pinned input is in the source archive, checks the license flags and required components, and writes `ffmpeg\` inside the app. It puts `ffmpeg-<build>-sources.tar` beside the installer. **Publish that archive in the same release as the installer.**

Both archives are stored in the GitHub prerelease `ffmpeg-9.0.2-pulsecast1` in the public [`pulsecast-releases`](https://github.com/bosswinner3000-wq/pulsecast-releases) repository, which the updater ignores. They are unchanged copies of the original prerelease in `bosswinner3000-wq/pulsecast`. The in-app source link comes from `sourceUrl` in `scripts/ffmpeg-release.json`. Keep that release available. A new FFmpeg build needs a new prerelease approved by Colin. The installer workflow uploads checksums only. `-WithoutFfmpeg` builds a test installer with no FFmpeg.

The app looks for FFmpeg at the configured path, then in `ffmpeg\`, then beside the app, then on PATH. It checks every bundled file against `ffmpeg-bundle.json` and refuses a damaged bundle. The app never downloads FFmpeg.

## RTMP tests

`tests/PulseCast.Rtmp.Tests` streams from the WPF window through the bundled FFmpeg to receivers on 127.0.0.1. The bundle has no FLV demuxer, so the receiver is a small RTMP server inside the tests. The bundle decodes the received H.264 keyframe, and Windows decodes the received AAC. The tests skip when no bundle is present. CI requires one.

The RTMPS test requires SChannel's untrusted-root error (`0x80090325`). The bundle's SChannel backend ignores `-ca_file`, so a custom certificate file has no effect and the tests have no trusted local RTMPS case.

To run them locally, build the project, put the bundle beside the test assembly, and run:

```powershell
dotnet build tests/PulseCast.Rtmp.Tests -c Release -o artifacts/rtmp-tests
./scripts/Add-BundledFfmpeg.ps1 -OutputDirectory artifacts/rtmp-tests/ffmpeg -SourceDirectory .work/ffmpeg-sources
$env:PULSECAST_CAMERA_BACKEND = 'sim'
dotnet test artifacts/rtmp-tests/PulseCast.Rtmp.Tests.dll --blame-hang --blame-hang-timeout 30s
```

## Licenses view

`ThirdPartyLicenses` in `PulseCast.Core` supplies the notices and the source link. The WinForms app shows them under Advanced, **Open-source licenses**. The WPF app can reuse the same data.

## Open decisions for Colin

| Decision | Owner | Status |
| --- | --- | --- |
| Storage location for the custom FFmpeg build and its sources | Colin | Approved: GitHub prerelease in the public `pulsecast-releases` repository (Jan 2, 2027) |
| H.264 patent licensing review | Colin | Open |
| Review of LGPLv3 choice, notices, and toolchain runtime handling | Colin | Open |
