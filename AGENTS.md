# PulseCast — Agent & Contributor Safety Rules

These rules apply to every AI coding agent and human contributor working on PulseCast.
They combine Colin's project rules, the engineering standards from
`docs/PULSECAST-KIMI-HANDOFF.md`, and machine-specific hazards on the Dell Latitude.

Read `docs/PROGRESS.md` and `docs/ARCHITECTURE.md` at session start, alongside this file.

## 1. Repositories and directories — get the location right

- **Canonical repo (source of truth):** `C:\PulseCast\pulsecast`
  Remote: `https://github.com/bosswinner3000-wq/pulsecast`.
  Verify with `git -C C:\PulseCast\pulsecast remote get-url origin` before running any git command.
- **Never edit or commit product code in `C:\PulseCast` root.** Root is a legacy GitLab clone
  (`pulsecast1/pulsecast`) plus runner files. Keep it for now — do not delete or run
  `cleanup-pulsecast.ps1` or clean its files without Colin's explicit approval.
- **`C:\PulseCast\.work` is scratch/tools, not product source.** Never treat checkouts under
  `.work\_extra-github` or `.work\_archive` as the active product clone.
- **Evidence lives in `C:\PulseCast\.evidence\`.** Never delete, overwrite, or "clean up" existing
  soak logs, reports, or benchmark evidence. Write new runs into new, timestamped/commit-named folders.
- **Never touch these untracked local files except to leave them alone:**
  `auto.key`, `auto.crt` (local test TLS keypair), `.work/`, and any local `pulsecast.json` or
  DPAPI key files beside a built executable.

## 2. Git safety — Colin's explicit approval gates

- **One coding agent per branch.** Before editing, run `git status --short` and
  `git branch --show-current`. If another agent's uncommitted changes are present (as on
  `feat/live-camera-capture`), do not switch branches, rebase, merge, stash, reset, clean, or
  overwrite them. Add only isolated files or ask Colin first.
- **Never without Colin's explicit approval in this conversation:**
  - `git push` (especially to `main` — pushing to `main` is never allowed directly)
  - merging a PR or branch
  - deleting local or remote branches (finished feature branches are kept)
  - force-pushing (`--force`, `--force-with-lease`) or pushing tags
  - `git reset --hard`, `git checkout -- <file>`, `git restore <file>`, `git clean`,
    `git stash` / `git stash drop` — these can destroy uncommitted work
  - `git commit` (ask before committing; never bundle unrelated dirty files into a commit)
- **Workflow:** branch from current `main` (`feat/...` or `fix/...`), open a PR. Update a branch
  from `main` with a normal merge commit, never rebase/force-push a reviewed branch.
- **Freeze during review.** Don't push new commits while a review of a frozen head is underway
  unless fixes are requested. Verify CI on the **exact head SHA** being merged — CI on an earlier
  commit does not count. Check post-merge CI on `main` after any approved merge.
- **Stage explicitly by path.** Never use `git add .` or `git add -A` (prevents staging keys,
  certificates, build outputs, or another agent's files).

## 3. Secrets, credentials, and privacy

- Never commit or hard-code stream keys, passwords, tokens, pairing secrets, private keys
  (`*.key`, `*.pfx`), or certificates (`*.crt`) into git. Keep `.env` files out of git.
- Stream keys are **never** written to `pulsecast.json`, logs, crash reports, telemetry, or
  diagnostics. Saved-key reuse is **opt-in, off by default**, DPAPI `CurrentUser` ciphertext only,
  stored in separate files beside the executable. Never log plaintext keys even in tests.
- Diagnostics and post-stream summaries must pass through `DiagnosticRedactor` so keys and
  destination credentials never leak. Tests that exercise saved keys use **dummy keys only**.
- `pulsecast.json` and DPAPI blobs live beside the executable in framework-dependent publishes —
  don't run tests or scripts that wipe an operator's real settings/key directory. Use temp dirs.
- Keep `.gitignore` covering secrets (`*.key`, `*.crt`, `*.pfx`, `.env*`, `**/pulsecast.json`).

## 4. Build and test safety (Windows, .NET 10, FFmpeg)

- SDK is pinned in `global.json` to **10.0.404** (roll-forward disabled, no prereleases). Use
  `. .\scripts\Ensure-DotNet.ps1` to provision into `.work/` if the SDK is missing. Do not change
  `global.json` or `TargetFramework` without asking Colin.
- There is **no `.sln` file** — build/test the project files directly:
  `src/PulseCast.Studio/PulseCast.Studio.csproj`, `tests/PulseCast.App.Tests/...`, `tests/PulseCast.Studio.Tests/...`, `tests/PulseCast.AvSkew.Tests/...`.
- **Always set `PULSECAST_CAMERA_BACKEND=sim` for automated tests.** Real Media Foundation /
  DeviceWatcher enumeration can hang parallel tests and touch physical webcams. Clear the variable
  (`Remove-Item Env:PULSECAST_CAMERA_BACKEND`) before launching the real app for hardware checks.
- Run tests with hang protection:
  `--blame-hang --blame-hang-timeout 30s`.
- **CI bar:** 0 warnings, 0 errors; both push and PR Windows CI runs green on the exact head.
- **Never weaken timeouts, read deadlines, lockouts, or TLS checks just to make a flaky test pass.**
  Diagnose root cause systematically; if a root cause can't be confirmed from available logs,
  mark it `NEEDS CONFIRMATION` rather than inventing an explanation.
- **FFmpeg is never downloaded or auto-installed by the PulseCast app.** Lookup order: configured path →
  verified `ffmpeg\` bundle → next to app → PATH. Only installer packaging fetches the pinned LGPL
  build (`docs/FFMPEG.md`). Never commit the binary or distribute it without its source archive.
  FFmpeg license compliance remains Colin's decision.

## 5. Dell hardware, UI, and network test safety

- **Ask Colin first and wait for confirmation** before any work that needs the physical Dell:
  launching the WinForms UI on the desktop, real webcam/mic/capture-card tests, fullscreen
  FlashBeep, A/V soak tests, live network ingest tests, or DPI/theme on-screen checks.
  Prefer CI mock tests (`PULSECAST_CAMERA_BACKEND=sim`, `MockHardware*`) for everything else.
- Only click through the UI when Colin has confirmed the Dell is free (PulseCast Dev previously
  held that role). Never run fullscreen FlashBeep or heavy soaks while Colin is using the laptop.
- Keep the laptop plugged in and awake for soaks; close heavy apps beforehand. Don't change Windows
  power plans, display settings, firewall rules, or network config permanently — restore or report
  any temporary change.
- **Network tests:** use a local receiver or a private/test stream with a dummy key. Never run
  against a real live production stream key. LAN servers (Remote, phone pairing) bind to local
  interfaces only, keep random pairing codes, expiry, per-client lockouts, read timeouts, and
  connection caps. **Never add port forwarding, UPnP exposure, WAN relaying, or public bind
  (`0.0.0.0` exposure beyond LAN without auth) for Remote/phone features.** Colin approved local
  HTTPS for the browser phone camera on Jan 2, 2027 (self-signed, DPAPI-protected key).
- Record hardware results honestly as **PASS / FAIL / NOT RUN / BLOCKED** with commit hash and
  evidence path. Never claim a soak, sync, or DPI pass that wasn't actually run to completion.

## 6. Product and security invariants — do not regress

These behaviors are already fixed and verified; protect them with tests when touching nearby code:

- **Encoder & overload:** Auto order NVENC → QSV → AMF → Windows (`h264_mf`) with runtime probe and `h264_mf` fallback
  (including hardware-fallback deadlock fix). Overload detection works at `drop_frames=0` with
  10-sample warm-up and a **500 kbps floor**. Quality never steps down without a user click.
- **Pacing & pipeline:** wall-clock frame pacing repeats the latest frame to hold fps when screen
  capture is slow. Static screens must not inflate P95 latency. Pipeline bridge to FFmpeg is
  **CPU named pipes — never claim zero-copy or GPU-direct submission**.
- **Outputs & TLS:** RTMPS verifies TLS certificates. WHIP uses `https://` (reject `whip://`),
  `-authorization`, `-bf 0`, and `+global_header` for tee. Dual-output lanes are isolated — one
  failing/reconnecting lane must not kill the other; clean up the vertical pipe in `StopAsync`;
  escape `|` in tee paths. Preserve tee `|` escaping.
- **Privacy off:** immediately covers/clears preview and program output, blanks phone feed, and
  **flushes the replay buffer** (never lets pre-privacy frames leak into a saved replay).
- **Remote & pairing:** UI-thread dispatch for commands/status; 503 when remote stops while a
  request waits; stalled-client read timeouts and connection caps; active lockouts not evicted;
  web requests have a deadline so buttons don't stay disabled forever. First-run steps remain
  screen-reader accessible.
- **Saved keys:** unreadable `pulsecast.json` never overwrites preferences defaults over existing
  encrypted keys; finishing or skipping first-run never deletes saved ciphertext; failed re-save
  keeps previous key. Never regress the two-launch regression tests from PR #20.
- **UI & accessibility:** keep the **dark teal identity** (`src/PulseCast.Studio/Theme/`). WCAG AA contrast
  (accent text ≥ 4.5:1, control borders ≥ 3:1 in both themes), visible keyboard focus, usable at
  880×640 and short windows, responsive web pages from 360px with `prefers-reduced-motion`.
- **Three design rules:** simpler than OBS (Auto defaults, one-click Go live, one Advanced toggle);
  plain English labels ("Your screen", "Video quality"); big honest preview showing what viewers get.

## 7. Honesty, claims, and engineering standards

1. **Only say something works if it was actually run.** End work phases with exact commands and
   real results; list what wasn't tested.
2. **Trust code over docs.** Docs (`README.md`, milestone docs, roadmaps, handoffs) lag behind code.
   Point out mismatches instead of coding to a stale doc. The PDF complaint table is a Dec 5
   snapshot (e.g. mobile remote "Not covered" there was later built as the 5.4 local web page).
3. **Never invent** API details, credentials, test counts, benchmark figures, legal conclusions,
   or CI links. Mark unconfirmed items `NEEDS CONFIRMATION` and ask.
4. **No OBS performance claim without a benchmark.** Milestone 6.3 writes the fair protocol first;
   numbers are published only if actually measured.
5. **Honest scope boundaries — never promised:** running OBS plugins unchanged, browser source,
   deep VST rack, wireless phone screen mirroring (AirPlay/Android cast), non-Windows OS support.
   Known unbuilt items (as of Dec 31, 2026 — verify in code): live Windows camera frames (in progress
   on `feat/live-camera-capture`), phone mic audio for the browser phone camera, headphone
   monitoring audio ("Monitor (mark only)" is mark-only), OS virtual camera driver, timed Fade,
   separate vertical recording, persisted layouts/sources, installer/updater/rollback, OBS import,
   payments/pricing.
6. **Dependencies:** stable, matching versions; verify prerelease or unusual package versions;
   Colin prefers free solutions with no hidden usage limits. Never add paid services or telemetry
   SDKs without approval.
7. **Money and data-critical code:** decimal/whole numbers only (never floats), atomic operations,
   double-spend protection, audit trail, reconcile check. Real-money or irreversible actions sit
   behind a feature flag that stays off until Colin approves.
8. **Legal, business, and money decisions belong to Colin** — list with owner and status, never
   decide unilaterally: pricing, payment provider, code signing certificate, FFmpeg distribution
   license, paid release timing. There are currently **no payments or pricing** in the product.

## 8. Workflow and reporting to Colin

- **Ask decisions as explicit clickable choices** (structured options), including permission to
  merge, to start the next milestone, or to run Dell hardware tests.
- Work in phases and stop to report after each. Keep `docs/PROGRESS.md` accurate and update it with
  milestone changes. Save a checkpoint after every milestone (branch names, tip hashes, open PRs,
  exact next step).
- Update Colin's existing shared project tracker if available rather than creating new trackers.
- Treat older generated instruction files, `plan.md`, GitLab CI files (`.gitlab-ci.yml`,
  `tools/ci/install-windows-runner.ps1`), and checkpoint `.md` files in `C:\PulseCast` root as
  **historical notes** — GitLab is no longer canonical. `scripts/Benchmark-Process.ps1` is a placeholder.
- Prefer Superpowers-style discipline where useful: brainstorm before big features, written plan,
  systematic debugging for failures, TDD for regressions, self-review before handing back.
