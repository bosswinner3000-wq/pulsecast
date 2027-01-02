# Milestone 6.1: Installer and quiet updates

Drafted against `main` at `710ff5d`. Each phase starts only with Colin's approval.

## Goal
A user installs PulseCast on a stock Windows PC, opens it, finishes first run, and later gets an update without hunting for .NET or FFmpeg. Telemetry samples contain no stream keys or destinations.

## What the code does today
- CI publishes a framework-dependent build, so the PC needs the .NET 10 Desktop Runtime. The project has no version number.
- `pulsecast.json` and the encrypted key files live beside the executable. An updater that replaces that folder could lose them.
- `FfmpegLocator` already looks beside the app before PATH, so a bundled `ffmpeg.exe` needs no lookup change.
- `libx264` is the software fallback and is hard-coded in `ReplayMp4Muxer`. The app also uses `h264_nvenc`, `h264_qsv`, `h264_amf`, `aac`, `tee`, `whip`, SRT, and RTMPS.
- `Program.cs` has no crash handler. `PipelineTelemetry` already writes `%LOCALAPPDATA%\PulseCast\telemetry\pipeline-last.json`.
- `DiagnosticRedactor` masks URLs and known secrets. A bare key it wasn't given would pass through.

## Phases (one PR each)

### 1. Move user data out of the install folder
Status: implemented. A `pulsecast.installed` marker beside the executable selects the installed location; phase 2 must ship that file. Migration copies only from beside the executable, so moving from an older portable folder elsewhere is not covered. If the copy still fails after brief retries, the app explains the problem and exits without changing anything.

- Add one `AppDataPaths` location: `%LOCALAPPDATA%\PulseCast\data` for installed builds.
- Keep beside-the-exe storage for dev builds and tests, so tests never touch real settings.
- Copy existing settings and encrypted key files over once. Leave the originals, never overwrite newer files, and keep the unreadable-config rules from PR #20.
- Done when tests cover migration, a failed copy, and an unreadable config.

### 2. Installer
Status: implemented with Velopack 1.2.161. `scripts/Build-Installer.ps1` builds an unsigned installer into `artifacts/installer/releases`, and `scripts/Test-Installer.ps1` installs, launches, and uninstalls it on a clean profile. The `PulseCast Installer` workflow runs both on demand and on PRs that touch packaging. It uploads only checksums and never publishes a release. The app installs to `%LOCALAPPDATA%\PulseCastApp`, and uninstalling keeps user data. Phase 4 adds FFmpeg.

- Ship `pulsecast.installed` beside the executable. Velopack installs under `%LOCALAPPDATA%\<packId>`, so pick an ID other than `PulseCast` to keep user data outside the install root.
- Add a version number and publish self-contained for `win-x64`.
- Per-user install with no admin prompt, a Start menu shortcut, and an uninstaller. Tool: Velopack (free, MIT), which also handles updates.
- A separate manual release workflow builds the installer and a checksum. Publishing a release stays Colin's call.
- Done when CI installs, launches in sim mode, and uninstalls on a clean runner.

### 3. Quiet updates
Status: implemented in `QuietUpdater` (policy) and `VelopackUpdateSource` (GitHub Releases), both in `PulseCast.Core`.

- An update applies silently when the app closes while idle. Closing while live, recording, starting, stopping, or saving a replay defers it to the next launch, where it applies before any session can start and relaunches the app. Each version gets one launch attempt. Nothing applies while another copy of PulseCast is open.
- The status line replaces the header hint and is hidden during a session. Failures go to `%LOCALAPPDATA%\PulseCast\telemetry\updates.log`.
- Only full packages with a matching SHA-256 are used, so no previous release is needed at build time. The checksum comes from the same feed as the package; it is not a code signature. Prereleases are ignored.
- `scripts/Test-Installer.ps1 -UpdateFeed` updates N to N+1 from a local folder. The app accepts that folder (`PULSECAST_TEST_UPDATE_FEED`) only with `PULSECAST_CAMERA_BACKEND=sim`.
- A future release must include the `.nupkg` and `releases.win.json` files from `artifacts/installer/releases`.

- `Program.cs` turns off Velopack's automatic apply at startup so this phase controls when updates apply. The release build will need to download the previous release for delta packages.
- Check once at startup in the background and download quietly. Apply on the next launch or when the app closes.
- Never apply or prompt while streaming or recording. This pulls one rule forward from 6.2 because restarting mid-stream is unsafe.
- One plain status line. No new settings page. A failed check stays silent and is logged locally.
- Update feed over HTTPS only, with integrity checks. Host: GitHub Releases on the separate public `bosswinner3000-wq/pulsecast-releases` repository, read without a token. Copies installed before this change still look in `bosswinner3000-wq/pulsecast`. A future workflow that publishes there from this repository needs its own token or GitHub App, because `GITHUB_TOKEN` only covers the repository running it.
- Keep the updater behind an interface so 6.2 can add staging and rollback.
- Done when an automated test updates version N to N+1 and settings and a dummy saved key survive.

### 4. Bundled FFmpeg
Status: `h264_mf` has replaced `libx264` (see `docs/FFMPEG.md`). The custom build, bundling, and licenses view are implemented.
- Build a minimal LGPL FFmpeg in CI with only the libraries the app needs, and archive every pinned input in the same job.
- Attach source archives to each release, include per-dependency notices, and add an in-app licenses view.
- Bundle that build in the installer. The app itself still never downloads FFmpeg.

### 5. Redacted crash and performance reports
Status: implemented in `LocalReports` and `SessionReportRecorder` in `PulseCast.Core`. Reports go to `%LOCALAPPDATA%\PulseCast\telemetry\reports`, and the newest 20 of each kind are kept. A performance report is written for each session that reached Running. Its outcome is `partial` when one of two destinations failed and the other kept going. P95 latency and capture drops are empty for sessions without screen capture. UI-thread errors are recorded and then show the usual WinForms error dialog. Native crashes that bypass .NET handlers leave no report.

- Catch unhandled exceptions in `Program.cs` and write a crash report under `%LOCALAPPDATA%\PulseCast\telemetry`.
- Write one small performance summary per session: version, encoder, fps, dropped frames, P95 latency, duration.
- Use an allowlist of fields. For crashes, record exception types, HRESULTs, and method names, and leave out free-text messages and file paths. Run everything through `DiagnosticRedactor` as a second layer.
- Cap the number of stored reports. Writing a report must never crash or delay the app.
- Local only, with an "Open reports folder" link in Advanced. Sending reports anywhere needs Colin's approval.
- Done when tests inject dummy keys and URLs into crashes and sessions and find none in the output.

## Decisions for Colin
| Decision | Needed by | Suggested default | Status |
|---|---|---|---|
| Installer tool and update host | Phase 2 | Velopack + GitHub Releases | Approved |
| Code signing certificate | Before public release | Unsigned for internal testing | Open |
| FFmpeg distribution license | Phase 4 | Minimal LGPL build with `h264_mf` | Approved; patent review open |
| Whether reports leave the PC | Phase 5 | Local only | Open |

## Out of scope (6.2)
Staged installs, one-click rollback, Safe Mode, and extensions.

## Acceptance
- Automated: phases 1 to 5 above, with both CI runs green.
- Manual, with Colin's approval: clean install, first run, and update on a stock Windows PC. Status: NOT RUN.
