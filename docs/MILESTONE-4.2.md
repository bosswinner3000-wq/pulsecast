# Milestone 4.2 — Audio sync and filters

Roadmap §4.2. GitHub pull request into `main` on `bosswinner3000-wq/pulsecast`.

## Goal
Filter-latency compensation so a filtered mic is not late, plain sync status from measured values, and a manual sync offset behind Advanced. Reuse 1.3 A/V skew tooling for filters on/off probes. No deep VST rack — honest limits documented.

## Base
- Branch: `feat/m42-audio-sync`
- Merged with: `main` (`758bd7b8489e3e11a7137895d83e86d6f87bbc6a`, Milestone 4.1 Audio Mixer via PR #12 and Phase 3)
- GitHub SoT: `bosswinner3000-wq/pulsecast`

## Scope delivered
- Each built-in filter reports a declared delay (`AudioFilterLatency`); channel sums enabled delays
- Mixer `ComputeOutputDelayMs` + delay lines use **differential** compensation: only the earlier channel is delayed by `max(0, peerFilterDelay - ownFilterDelay) + ownManualOffset`
- Solo mix (`ProcessAlignedSolo`) applies only that channel's manual offset; a missing peer's filter budget is not applied
- Built-in Reduce noise / EQ / Compressor run on the real mix path in `CaptureSession` (`ProcessAlignedPair` / `ProcessAlignedSolo`)
- Plain sync status per source: `In sync` / `Mic about N ms late` / `Not measured yet` — **measured values only**
- Manual sync offset per source behind the mixer **Advanced** disclosure (−250…+250 ms), labeled delay-only
- Offset, delay, and measured-skew inputs clamp NaN / Infinity / out-of-range values
- Delay lines are locked so UI offset/filter changes and privacy/stop reset do not race the mix thread
- Privacy off / stop reset meters and delay lines; level, mute, filters, and manual offset stay put
- `FilterSyncCompare` reuses 1.3 `SkewMatcher` targets for filters-off vs filters-on recordings
- Honesty: no deep VST rack; live A/V drift is not wired into the strip; Monitor remains mark-only from 4.1

## Explicit honesty / deferrals
- **Deep VST / plugin rack** — not promised; built-in Reduce noise / EQ / Compressor only
- **Declared filter delay** — built-in filter latencies are declared budgets (Reduce noise 8 ms, EQ 1 ms, Compressor 2 ms), not measured latency, look-ahead, or a hardware probe. Pair compensation delays only the earlier source by the budget difference
- **Sync status** — The app and the remote page hide the status until a measured skew value is supplied (Jan 2, 2027). Live probe wiring into the mixer strip is **not in this build**
- **Manual offset** — delay line only. A negative offset can pull a source earlier only against existing compensation delay; it is not hardware clock sync
- **Video-path delay for filter max** — mic↔desktop compensation is wired; full glass-to-glass A/V proof is AvSkew + Dev soak
- Live Dell soak, real microphone, real WASAPI desktop loopback, real A/V lip-sync soak, and real headphone monitoring — **NOT RUN** (deferred to the post-UI lump-sum hardware pass)

## Acceptance matrix

| Criterion | Status | Evidence |
| --- | --- | --- |
| Filters report delay; mixer compensates differentially | **PASS** (unit) | `AudioSyncTests` |
| Solo source ignores missing peer filter budget | **PASS** (unit) | `ProcessAlignedSolo_DoesNotDelayByMissingPeerFilterBudget` |
| Filters run on the mix path; bypass when off | **PASS** (unit) | aligned-pair + CaptureSession tests |
| Plain sync status from measured values | **PASS** (unit) | status format tests + UI labels |
| Live A/V drift wired into the strip | **NOT WIRED** | honesty string; status stays `Not measured yet` |
| Manual offset behind Advanced | **PASS** (unit) | `MainFormAudioSyncTests` write-through |
| Offset / delay bounds including NaN | **PASS** (unit) | clamp tests |
| Reuse 1.3 skew tooling filters on/off | **PASS** (unit) | `FilterSyncCompareTests` + av-skew README |
| No deep VST rack (honest limits) | **PASS** | `DeepVstHonesty` + this doc |
| Live soak / Dell / physical audio hardware | **NOT RUN** | Dev ownership |

## How to run unit tests
```powershell
dotnet test .\tests\PulseCast.App.Tests\PulseCast.App.Tests.csproj -c Release
dotnet test .\tests\PulseCast.AvSkew.Tests\PulseCast.AvSkew.Tests.csproj -c Release
```
