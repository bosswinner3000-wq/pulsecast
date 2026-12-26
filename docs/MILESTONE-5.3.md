# Milestone 5.3 — Replay, virtual camera, studio mode

Roadmap §5.3. GitHub pull request into `main` on `bosswinner3000-wq/pulsecast`.

## Goal
Replay buffer and virtual camera (off until enabled), optional studio mode with preview/program Take (not the default window), and Advanced hotkeys for go live, stop, mute, layout switch, save replay, and take — with honesty for OS virtual-cam, global hotkeys, Fade blend, and soak gaps.

## Base
- Branch: `feat/m53-replay-studio-hotkeys`
- Merged with: `main` (`77e3b89a4ab43b4734fa98b16d4d762485aae33e`, Milestone 5.2 via PR #15)
- GitHub SoT: `bosswinner3000-wq/pulsecast`

## Scope delivered
- `ReplayBuffer` — off by default; enable + seconds; circular window of JPEG frames using actual frame duration; 128 MiB memory cap; flush/dispose; save-path traversal and reserved-name checks
- Save writes a playable H.264 `.mp4` by muxing buffered JPEG frames through FFmpeg (`image2` → `libx264` / `yuv420p` / `+faststart`). Missing or failed FFmpeg returns an honest error and does not leave a garbage `.mp4`
- **Save Replay** button and F11 hotkey, with status text showing the saved path or error
- `VirtualCameraOutput` — off by default; in-process frame slot; start/stop/dispose clears the slot
- `StudioMode` — optional; Preview vs Program labels; **Take** button and F6 hotkey; privacy cover hides program frames; **not** the default window
- Take currently cuts. Fade remains a listed choice; timed blend is deferred
- `StudioHotkeys` + `HotkeyDispatcher` + `ISessionCommands` — Go live / Stop / Mute / Layout switch / Save replay / Take
- Prefs on `StreamConfig` / `StreamPreferences` / `ConfigurationService` (no secrets)
- MainForm Advanced disclosure: replay, virtual camera, studio + transition, hotkey boxes, honesty label
- Form `KeyPreview` + `ProcessCmdKey` dispatch; hotkeys ignore typing in text boxes; invalid/duplicate hotkeys surface validation instead of silently reverting; unregister on dispose
- Docs: this file and `docs/ARCHITECTURE.md`

## Explicit honesty / deferrals
- **OS virtual-cam driver** — in-process enable/start/stop is unit-tested; DirectShow/Media Foundation driver install and other-app pickup are not claimed proven green
- **Replay save** — JPEG window, FFmpeg mux args, path checks, and playable-container checks are unit-tested; live encoder soak is not claimed proven green
- **Studio Fade** — Take cuts. Timed Fade blend is deferred and is not marked PASS
- **Studio mode** — optional Advanced switch; does not become the default preview window
- **Hotkeys** — window-focus bindings are unit-tested; OS-wide global hotkey contention is not claimed proven green
- **Memory cap** — replay keeps the configured seconds or 128 MiB of JPEG frames, whichever comes first
- Physical hardware / live ingest / Dell soak — **NOT RUN** (deferred to the post-5.5 lump-sum pass)

## Acceptance matrix

| Criterion | Status | Evidence |
| --- | --- | --- |
| Replay off until enabled | **PASS** (unit) | `ReplayBufferTests`, `MainFormReplayStudioTests` |
| Replay bounds / 30fps duration / JPEG cap / flush / dispose / path checks | **PASS** (unit) | `ReplayBufferTests` |
| Save Replay UI + playable MP4 mux | **PASS** (unit) | Save button/hotkey, FFmpeg args, `ftyp` check |
| Virtual camera off until enabled | **PASS** (unit) | `VirtualCameraOutputTests`, MainForm Advanced |
| Virtual camera lifecycle / honesty | **PASS** (unit) | start/stop/dispose + honesty constants |
| Studio mode optional / not default window | **PASS** (unit) | `StudioModeTests`, MainForm + vertical preview chrome |
| Studio Preview / Program / Take | **PASS** (unit) | `MainFormReplayStudioTests.StudioTake_MovesPreviewLookToProgram` |
| Cut transition | **PASS** (unit) | Take applies a cut |
| Fade timed blend | **DEFERRED** | honesty copy; Take cuts |
| Studio privacy cover | **PASS** (unit) | `StudioModeTests.PrivacyCover_HidesProgramFrame_AndBlocksNewPreview` |
| Privacy flushes replay | **PASS** (unit) | `StreamServiceReplayPrivacyTests` |
| Hotkeys go live / stop / mute / layout / save / take | **PASS** (unit) | `StudioHotkeysTests`, `MainFormReplayStudioTests` |
| Digit hotkeys (`Ctrl+1` → `D1`) | **PASS** (unit) | `StudioHotkeysTests` |
| Invalid / duplicate hotkey feedback | **PASS** (unit) | `MainFormReplayStudioTests.InvalidHotkey_ShowsValidation_AndDoesNotDispatch` |
| Hotkeys configured in Advanced | **PASS** (unit) | Advanced panel + defaults F9/F10/F8/F7/F11/F6 |
| Hotkeys ignore typing / reject reserved / unregister | **PASS** (unit) | `StudioHotkeysTests`, MainForm ProcessCmdKey hook |
| OS virtual-cam / soak honesty | **PASS** (unit) | honesty constants + `replayStudioHonestyLabel` |
| Live soak / Dell / real virtual-cam consumers | **NOT RUN** | deferred hardware pass |

## How to run unit tests
```powershell
dotnet test .\tests\PulseCast.App.Tests\PulseCast.App.Tests.csproj -c Release
dotnet test .\tests\PulseCast.AvSkew.Tests\PulseCast.AvSkew.Tests.csproj -c Release
```
