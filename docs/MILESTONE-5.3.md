# Milestone 5.3 — Replay, virtual camera, studio mode

Roadmap §5.3. GitHub pull request into `main` on `bosswinner3000-wq/pulsecast`.

## Goal
Replay buffer and virtual camera (off until enabled), optional studio mode with cut/fade (not the default window), and Advanced hotkeys for go live, stop, mute, and layout switch — with honesty for OS virtual-cam, global hotkeys, and soak gaps.

## Base
- Branch: `feat/m53-replay-studio-hotkeys`
- Merged with: `main` (`77e3b89a4ab43b4734fa98b16d4d762485aae33e`, Milestone 5.2 via PR #15)
- GitHub SoT: `bosswinner3000-wq/pulsecast`

## Scope delivered
- `ReplayBuffer` — off by default; enable + seconds; circular window with a 32 MiB cap; flush/dispose; save-path traversal checks
- `VirtualCameraOutput` — off by default; in-process frame slot; start/stop/dispose clears the slot
- `StudioMode` — optional; Cut/Fade; preview → program Take; privacy cover hides program frames; **not** the default window
- `StudioHotkeys` + `HotkeyDispatcher` + `ISessionCommands` — Go live / Stop / Mute / Layout switch
- Prefs on `StreamConfig` / `StreamPreferences` / `ConfigurationService` (no secrets)
- MainForm Advanced disclosure: replay, virtual camera, studio + transition, hotkey boxes, honesty label
- Form `KeyPreview` + `ProcessCmdKey` dispatch; hotkeys ignore typing in text boxes; unregister on dispose
- Docs: this file and `docs/ARCHITECTURE.md`

## Explicit honesty / deferrals
- **OS virtual-cam driver** — in-process enable/start/stop is unit-tested; DirectShow/Media Foundation driver install and other-app pickup are not claimed proven green
- **Replay save** — bounded buffer, path checks, and file write are unit-tested; live encoder MP4 soak is not claimed proven green
- **Studio mode** — optional Advanced switch; does not become the default preview window
- **Hotkeys** — window-focus bindings are unit-tested; OS-wide global hotkey contention is not claimed proven green
- Physical hardware / live ingest / Dell soak — **NOT RUN** (deferred to the post-5.5 lump-sum pass)

## Acceptance matrix

| Criterion | Status | Evidence |
| --- | --- | --- |
| Replay off until enabled | **PASS** (unit) | `ReplayBufferTests`, `MainFormReplayStudioTests` |
| Replay bounds / flush / dispose / path checks | **PASS** (unit) | `ReplayBufferTests` |
| Virtual camera off until enabled | **PASS** (unit) | `VirtualCameraOutputTests`, MainForm Advanced |
| Virtual camera lifecycle / honesty | **PASS** (unit) | start/stop/dispose + honesty constants |
| Studio mode optional / not default window | **PASS** (unit) | `StudioModeTests`, MainForm + vertical preview chrome |
| Cut / Fade transitions | **PASS** (unit) | `StudioModeTests`, `studioTransitionComboBox` |
| Studio privacy cover | **PASS** (unit) | `StudioModeTests.PrivacyCover_HidesProgramFrame_AndBlocksNewPreview` |
| Hotkeys go live / stop / mute / layout | **PASS** (unit) | `StudioHotkeysTests`, `MainFormReplayStudioTests` |
| Hotkeys configured in Advanced | **PASS** (unit) | Advanced panel + defaults F9/F10/F8/F7 |
| Hotkeys ignore typing / reject reserved / unregister | **PASS** (unit) | `StudioHotkeysTests`, MainForm ProcessCmdKey hook |
| OS virtual-cam / soak honesty | **PASS** (unit) | honesty constants + `replayStudioHonestyLabel` |
| Live soak / Dell / real virtual-cam consumers | **NOT RUN** | deferred hardware pass |

## How to run unit tests
```powershell
dotnet test .\tests\PulseCast.App.Tests\PulseCast.App.Tests.csproj -c Release
dotnet test .\tests\PulseCast.AvSkew.Tests\PulseCast.AvSkew.Tests.csproj -c Release
```
