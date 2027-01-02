# Milestone 6.3 — OBS comparison method

This is the method for comparing PulseCast with OBS Studio on the same Windows PC. It covers dropped frames, encoder load, and the cost of a second canvas, which the roadmap asks 6.3 to test.

**Status:** method written. Benchmark: **NOT RUN**. No results exist, and this document makes no claim about which app is faster.

## Existing tooling
- `scripts/Benchmark-Process.ps1` and `scripts/Summarize-Benchmarks.ps1` are placeholders.
- `tools/engine-perf` measures only the PulseCast engine with synthetic frames. Its results are for comparing PulseCast builds and are not used here.
- PulseCast telemetry (1.4), overload detection (1.6), and `tools/av-skew` (1.3) supply supporting evidence, as described below.
- A repeatable test source, a resource sampler, and a receiver-side frame counter still have to be chosen or built. They are developer tools and are not shipped to users.

## Before the first run
Write a run sheet and commit it before collecting any results. It fixes:
- The PC, Windows build, graphics driver, power plan, and display setup.
- The PulseCast commit and FFmpeg build, and the OBS Studio release. Use an installed release build of PulseCast and a current stable OBS release.
- The test source, tools, and exact settings for every scenario.
- Warm-up time, measured duration, number of repeats, cooldown, and the rules for discarding a run.
- The smallest difference worth reporting for each measure.

Colin approves the run sheet, the run lengths, and any session on the Dell.

## Fair conditions
- Run one app at a time on the same PC, plugged in, with other heavy apps closed.
- Feed both apps the same repeatable source: a recorded or generated clip with motion and audio, played on the captured screen. Use a live camera only in a scenario that names it.
- Match output resolution, frame rate, codec, encoder, preset, video and audio bitrate, keyframe interval, and audio sample rate. Read PulseCast's values from `FfmpegCommandBuilder` and the active settings, then set OBS to match. List any setting that cannot be matched.
- Keep the preview visible in both apps at the same window size. Turn off replay, local recording, remote control, audio filters, and automatic bitrate changes unless a scenario requires them.
- Send both apps over RTMP to the same local or private receiver, using dummy keys. Prefer a receiver on another machine so its load is not counted.
- Do not lower quality during a run. Record any overload warning instead.

## Scenarios
| Scenario | What runs | Purpose |
| --- | --- | --- |
| Idle | Each app open with the source, not streaming | Baseline cost |
| Standard | Screen and desktop audio, one landscape output | Main comparison |
| Second canvas | Standard plus a vertical output from the same sources | Cost of the second canvas |
| Under load | Standard with a fixed background load | Behavior near overload |
| Defaults (optional) | Each app as its first-run setup configures it | What a new user gets |

Run Standard and Second canvas with the hardware encoder, and Standard again with the software encoder. If the apps share no software encoder, mark that case BLOCKED.

For the second canvas, PulseCast uses **Also send to**. OBS uses its built-in support if that can send a vertical output to the test receiver, or else a named plugin and version. Match the vertical crop and layout, and report each output separately. If no equivalent OBS setup exists, mark the comparison BLOCKED and report only PulseCast's added cost over Standard.

Report Defaults on its own, because the settings differ.

## Procedure
1. Restart the PC, let it settle, and confirm the run sheet settings in both apps.
2. Do a short trial run of each app to check that the receiver gets the expected picture and sound. Discard it.
3. For each scenario, alternate the apps and swap which one goes first on each repeat. Let the PC cool between runs.
4. Start the source from the same point, start streaming (skip this for Idle), wait out the warm-up, then measure for the fixed duration. Mark the measured interval in the receiver recording, for example with the source frame counter.
5. Save the receiver recording (except for Idle), samples, and app logs for every run in a new evidence folder.
6. Keep failed runs. A crash, disconnect, or fallback to another encoder is a result.

## Measures
Compare the apps only with measures taken the same way for both. Idle uses only the resource measures. If one app captures and previews while idle and the other does not, record that and do not treat Idle as a like-for-like comparison.

| Measure | How it is taken |
| --- | --- |
| Delivered frame rate | Frames in the measured interval of the receiver recording divided by that interval's length |
| Missed frames | Expected output frames in the measured interval minus the distinct source frames delivered in it. The source runs at the output frame rate and carries a frame counter inside every crop that never repeats during the run, so a repeated or absent frame counts once |
| Encoder load | CPU use and GPU video-encode use, sampled by one external tool |
| Other resources | Memory and overall GPU use from the same tool |
| Picture quality | Delivered bitrate, plus a comparison of delivered frames with the source |
| Audio sync | `tools/av-skew` flash and beep analysis on each recording, in a separate run |

Count the app and every process it starts, including all FFmpeg processes for PulseCast. PulseCast repeats frames to hold its frame rate, so delivered frame rate alone can hide missed frames.

Each app's own counters are supporting evidence only, because the apps define them differently. For PulseCast these are `v_drop`, pipeline latency, vertical canvas timing, and overload warnings. Copy `pipeline-last.json` after each run, since the next run overwrites it. Use it only if it was written during that run. A failed session can leave an older file in place, so record telemetry as unavailable in that case. For OBS these are its rendering lag, encoding lag, and network drop counters.

## Reporting
- Publish every scenario and every run, including runs where PulseCast does worse.
- Report the median and the range across repeats. Call a difference inconclusive when it is below the limit in the run sheet or the ranges overlap.
- For the second canvas, also report each app's change from its own Standard result.
- Include the run sheet, unmatched settings, discarded runs with reasons, and redacted raw data.
- Limit conclusions to the tested PC, versions, and scenarios. Describe PulseCast's path to FFmpeg as CPU named pipes.
- Remove keys, destinations, and personal details before publishing. Colin approves publication.

## Acceptance
| Item | Status |
| --- | --- |
| Comparison method written | Done |
| Run sheet approved by Colin | Open |
| Measurement tools chosen | Open |
| Benchmark run on hardware | **NOT RUN** |
| Results published | Not started |
