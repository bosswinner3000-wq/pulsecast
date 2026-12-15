# Milestone 4.2 — Audio sync and filters

Roadmap §4.2. Build-only branch for PulseCast Dev handoff (no PR opened by this Project).

## Goal
Filter-latency compensation so a filtered mic is not late, plain sync status from measured values, and a manual sync offset behind Advanced. Reuse 1.3 A/V skew tooling for filters on/off probes. No deep VST rack — honest limits documented.

## Base
- Branch: `feat/m42-audio-sync`
- Stacked on: `feat/m41-audio-mixer` @ `e2ad038`
- GitHub SoT: `bosswinner3000-wq/pulsecast`

## Scope delivered
- Each built-in filter reports a declared delay (`AudioFilterLatency`); channel sums enabled delays
- Mixer `ComputeOutputDelayMs` + delay lines align mic/desktop so filter delay does not leave the mic late
- Plain sync status per source: `In sync` / `Mic about N ms late` / `Not measured yet` — **measured values only**
- Manual sync offset per source behind the mixer **Advanced** disclosure (−250…+250 ms)
- `FilterSyncCompare` reuses 1.3 `SkewMatcher` targets for filters-off vs filters-on recordings
- Honesty: no deep VST rack; OBS stays ahead on plugin chains

## Explicit honesty / deferrals
- **Deep VST / plugin rack** — not promised; built-in Reduce noise / EQ / Compressor only
- **Video-path delay for filter max** — mic↔desktop compensation is wired; full glass-to-glass A/V proof is AvSkew + Dev soak
- **Measured sync status** — UI shows measured skew when set; live probe wiring to status is Dev soak / operator
- Live Dell soak — **NOT RUN** (Dev ownership)

## Acceptance matrix

| Criterion | Status | Evidence |
| --- | --- | --- |
| Filters report delay; mixer compensates | **PASS** (unit) | `AudioSyncTests` |
| Plain sync status from measured values | **PASS** (unit) | status format tests + UI labels |
| Manual offset behind Advanced | **PASS** (unit) | `MainFormAudioSyncTests` |
| Reuse 1.3 skew tooling filters on/off | **PASS** (unit) | `FilterSyncCompareTests` + av-skew README |
| No deep VST rack (honest limits) | **PASS** | `DeepVstHonesty` + this doc |
| Live soak / Dell | **NOT RUN** | Dev ownership |

## How to run unit tests
```powershell
dotnet test .\tests\PulseCast.App.Tests\PulseCast.App.Tests.csproj -c Release
dotnet test .\tests\PulseCast.AvSkew.Tests\PulseCast.AvSkew.Tests.csproj -c Release
```
