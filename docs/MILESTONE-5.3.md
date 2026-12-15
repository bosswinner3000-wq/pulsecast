# Milestone 5.3 — Replay, virtual camera, studio mode

Roadmap §5.3. Build-only branch for PulseCast Dev handoff (no PR opened by this Project).

## Goal
Replay buffer and virtual camera (off until enabled), optional studio mode with cut/fade (not the default window), and Advanced hotkeys for go live, stop, mute, and layout switch — with honesty for OS virtual-cam and soak gaps.

## Base
- Branch: `feat/m53-replay-studio-hotkeys`
- Stacked on: `feat/m52-dual-output` @ `c7480fb`
- GitHub SoT: `bosswinner3000-wq/pulsecast`

## Scope delivered
- `ReplayBuffer` — off by default; enable + seconds; circular window; `TrySaveReplay`
- `VirtualCameraOutput` — off by default; enable/start/stop with OS-driver honesty
- `StudioMode` — optional; Cut/Fade; preview → program Take; **not** the default window
- `StudioHotkeys` + `HotkeyDispatcher` + `ISessionCommands` — Go live / Stop / Mute / Layout switch
- Prefs on `StreamConfig` / `StreamPreferences` / `ConfigurationService` (no secrets)
- MainForm Advanced disclosure: replay, virtual camera, studio + transition, hotkey boxes, honesty label
- Form `KeyPreview` + `ProcessCmdKey` dispatch; test hook `ProcessHotkeyForTests`
- Docs: this file

## Explicit honesty / deferrals
- **OS virtual-cam driver** — enable/start unit-tested; full DirectShow/MF driver install and other-app pickup not claimed proven green
- **Replay / virtual-cam soak** — save/start paths unit-tested; live soak is PulseCast Dev evidence
- **Studio mode** — optional Advanced switch; does not become the default preview window
- Live Dell soak — **NOT RUN** (Dev ownership)
- No GitHub PR from this Project (push-only)

## Acceptance matrix

| Criterion | Status | Evidence |
| --- | --- | --- |
| Replay off until enabled | **PASS** (unit) | `ReplayBufferTests`, `MainFormReplayStudioTests` |
| Virtual camera off until enabled | **PASS** (unit) | `VirtualCameraOutputTests`, MainForm Advanced |
| Studio mode optional / not default window | **PASS** (unit) | `StudioModeTests`, MainForm + vertical preview chrome |
| Cut / Fade transitions | **PASS** (unit) | `StudioModeTests`, `studioTransitionComboBox` |
| Hotkeys go live / stop / mute / layout | **PASS** (unit) | `StudioHotkeysTests`, `MainFormReplayStudioTests` |
| Hotkeys configured in Advanced | **PASS** (unit) | Advanced panel + defaults F9/F10/F8/F7 |
| OS virtual-cam / soak honesty | **PASS** (unit) | honesty constants + `replayStudioHonestyLabel` |
| Live soak / Dell | **NOT RUN** | Dev ownership |

## How to run unit tests
```powershell
dotnet test .\tests\PulseCast.App.Tests\PulseCast.App.Tests.csproj -c Release
dotnet test .\tests\PulseCast.AvSkew.Tests\PulseCast.AvSkew.Tests.csproj -c Release
```
