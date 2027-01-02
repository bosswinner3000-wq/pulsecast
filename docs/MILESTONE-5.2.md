# Milestone 5.2 — Second destination and dual output

Roadmap §5.2. GitHub pull request into `main` on `bosswinner3000-wq/pulsecast`.

## Goal
Add a second destination as **Also send to** (not a protocol class), route landscape → primary and vertical (2.3) → also, with per-destination status and reconnect so one failure does not end the other.

## Base
- Branch: `feat/m52-dual-output`
- Merged with: `main` (`ecb28ce5c9e130defd976dba77dd5656c93312e6`, Milestone 5.1 via PR #14)
- GitHub SoT: `bosswinner3000-wq/pulsecast`

## Scope delivered
- `DualOutput` + `AlsoSendToChoices` (Off + same catalog as primary) — not a new protocol family
- `DestinationLaneSet` / `DestinationLaneState` — per-destination status lines (Landscape / Vertical)
- StreamService dual publisher: independent primary + also FFmpeg processes; one fail/reconnect leaves the peer running
- Also-send-to config on `StreamConfig` / preferences (URL persisted after query/userinfo strip; also stream key ephemeral)
- CapturePipeBridge optional vertical publish pipes for WindowsCapture dual
- FFmpeg synthetic vertical size (`1080x1920`) for the also lane
- MainForm: **Also send to** picker, also URL/key, honesty, primary/also lane status, wrapping labels
- Both lanes keep Milestone 5.1 FFmpeg 8+ rules: WHIP `-authorization` after inputs, `-bf 0`, `https://` (or localhost `http://` with no Bearer token), tee `authorization=` + `-flags +global_header` when Save a copy is on the primary lane
- `EscapeTeeOptionValue` double-escapes `:`, `]`, and `\` (`\\:`, `\\]`, `\\\\`) and single-escapes `|` as `\|`. FFmpeg 8+ `av_get_token` treats a double-escaped `\\|` as a slave separator
- Also-send-to validation reuses primary WHIP/SRT/RTMP rules, including SRT passphrase 10–79, WHIP CR/LF/control rejection, no Bearer token over plain `http://`, and rejection of `whip://` / `whips://`
- Docs: this file; ARCHITECTURE notes dual destination

## Explicit honesty / deferrals
- **Live dual receiver proof** — publisher path unit-tested; both destinations receiver-proven is still outstanding soak evidence
- **WindowsCapture dual reconnect** — shared capture bridge is not torn down when the peer lane is still active; landscape pipe recreate while also is live is limited (synthetic dual reconnect is covered)
- **Also send to + Record to this PC** — rejected in validation for now (publish destinations only)
- **Separate vertical recording file** — wired later: Record to this PC under Also send to writes its own MP4. Save a copy stays on the landscape/primary lane
- Live dual-destination ingest, live SRT/WHIP servers, and Dell hardware — **NOT RUN** (deferred to the post-5.5 hardware/network pass)

## Acceptance matrix

| Criterion | Status | Evidence |
| --- | --- | --- |
| Also send to (not protocol class) | **PASS** (unit) | `DualOutputTests`, `MainFormDualOutputTests` |
| Landscape → primary, vertical → also | **PASS** (unit) | `DualOutput.BuildAlsoLaneConfig`, canvas routing |
| Per-destination status | **PASS** (unit) | `DestinationLaneSet`, MainForm lane labels |
| One fail does not kill the other | **PASS** (unit) | `StreamServiceDualOutputTests`, lane set tests |
| Independent reconnect | **PASS** (unit) | `StreamServiceDualOutputTests` also-lane republish |
| Dual-lane WHIP/SRT/RTMP FFmpeg 8+ args | **PASS** (unit) | `DualOutputFfmpegAndSecurityTests` |
| Tee option escape (`\\:` / `\\]` / `\\\\`, `\|` for pipe) | **PASS** (unit) | `EscapeTeeOptionValue_DoublesEscapesForColonBracketAndBackslash_SingleEscapesPipe` |
| Second-destination secret redaction | **PASS** (unit) | `DualOutputFfmpegAndSecurityTests` |
| Receiver-proven dual | **PARTIAL** | honesty note; live soak still required |
| Live dual ingest / SRT / WHIP / Dell | **NOT RUN** | deferred to post-5.5 pass |

## How to run unit tests
```powershell
dotnet test .\tests\PulseCast.App.Tests\PulseCast.App.Tests.csproj -c Release
dotnet test .\tests\PulseCast.AvSkew.Tests\PulseCast.AvSkew.Tests.csproj -c Release
```
