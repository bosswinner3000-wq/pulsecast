<h1>
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="assets/brand/pulsecast-logo-dark.svg" />
    <img src="assets/brand/pulsecast-logo-light.svg" alt="PulseCast" height="64" />
  </picture>
</h1>

Experimental Windows-first streaming platform focused on simplicity, recovery, and measurable performance.

## Canonical repository

**Source of truth:** [github.com/bosswinner3000-wq/pulsecast](https://github.com/bosswinner3000-wq/pulsecast).

Clone:

```text
https://github.com/bosswinner3000-wq/pulsecast.git
```

Issues, pull requests, Windows CI, and releases for PulseCast live on that GitHub project.
The former GitLab project and older GitHub mirrors are historical; do not treat them as active development remotes.

## Project docs and safety rules

- **Agent / contributor safety rules:** [`AGENTS.md`](AGENTS.md) (also enforced in `.cursor/rules/pulsecast-safety.mdc`)
- **Official roadmap ("PulseCast Roadmap: Beyond OBS"):** [`docs/PULSECAST-ROADMAP.md`](docs/PULSECAST-ROADMAP.md) — active build plan since Dec 8, 2026 (status notes at top)
- **Combined handoff and engineering standards:** [`docs/PULSECAST-KIMI-HANDOFF.md`](docs/PULSECAST-KIMI-HANDOFF.md) — snapshot Dec 30, 2026; verify live git/CI state first
- **OBS complaints mapping:** [`docs/OBS-Complaints-Mapped-to-PulseCast.pdf`](docs/OBS-Complaints-Mapped-to-PulseCast.pdf) — the eight OBS pain points driving the roadmap
- **Live progress and architecture:** [`docs/PROGRESS.md`](docs/PROGRESS.md), [`docs/ARCHITECTURE.md`](docs/ARCHITECTURE.md)

## Installer

`scripts/Build-Installer.ps1` builds an unsigned Windows installer with Velopack, and the manual `PulseCast Installer` workflow does the same in CI. It bundles .NET and a custom LGPL FFmpeg build once one is pinned. See `docs/MILESTONE-6.1.md` and `docs/FFMPEG.md`.

## MVP Goals
- RTMP/RTMPS streaming
- Hardware encoding (NVENC/QSV/AMF)
- Simple UI
- OBS benchmarking
- Native Windows capture in future milestones
