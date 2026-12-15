# Milestone 5.2 — Second destination and dual output

Roadmap §5.2. Build-only branch for PulseCast Dev handoff (no PR opened by this Project).

## Goal
Add a second destination as **Also send to** (not a protocol class), route landscape → primary and vertical (2.3) → also, with per-destination status and reconnect so one failure does not end the other.

## Base
- Branch: `feat/m52-dual-output`
- Stacked on: `feat/m51-more-outputs` @ `e079906`
- GitHub SoT: `bosswinner3000-wq/pulsecast`

## Scope delivered
- `DualOutput` + `AlsoSendToChoices` (Off + same catalog as primary) — not a new protocol family
- `DestinationLaneSet` / `DestinationLaneState` — per-destination status lines (Landscape / Vertical)
- StreamService dual publisher: independent primary + also FFmpeg processes; one fail/reconnect leaves the peer running
- Also-send-to config on `StreamConfig` / preferences (URL persisted; also stream key ephemeral)
- CapturePipeBridge optional vertical publish pipes for WindowsCapture dual
- FFmpeg synthetic vertical size (`1080x1920`) for the also lane
- MainForm: **Also send to** picker, also URL/key, honesty, primary/also lane status
- Vertical honesty updated for Also send to; dual receiver proof deferred to Dev

## Explicit honesty / deferrals
- **Live dual receiver proof** — publisher path unit-tested; both destinations receiver-proven is PulseCast Dev soak evidence
- **WindowsCapture dual reconnect** — shared capture bridge is not torn down when the peer lane is still active; landscape pipe recreate while also is live is limited (synthetic dual reconnect is covered)
- **Also send to + Record to this PC** — rejected in validation for now (publish destinations only)
- Live Dell soak — **NOT RUN** (Dev ownership)
- No GitHub PR from this Project (push-only)

## Acceptance matrix

| Criterion | Status | Evidence |
| --- | --- | --- |
| Also send to (not protocol class) | **PASS** (unit) | `DualOutputTests`, `MainFormDualOutputTests` |
| Landscape → primary, vertical → also | **PASS** (unit) | `DualOutput.BuildAlsoLaneConfig`, canvas routing |
| Per-destination status | **PASS** (unit) | `DestinationLaneSet`, MainForm lane labels |
| One fail does not kill the other | **PASS** (unit) | `StreamServiceDualOutputTests`, lane set tests |
| Independent reconnect | **PASS** (unit) | `StreamServiceDualOutputTests` also-lane republish |
| Receiver-proven dual | **PARTIAL** | honesty note; Dev soak |
| Live soak / Dell | **NOT RUN** | Dev ownership |

## How to run unit tests
```powershell
dotnet test .\tests\PulseCast.App.Tests\PulseCast.App.Tests.csproj -c Release
dotnet test .\tests\PulseCast.AvSkew.Tests\PulseCast.AvSkew.Tests.csproj -c Release
```
