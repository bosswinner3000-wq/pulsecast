# Milestone 1
Compilable Windows RTMP prototype.
- Build passes in the active GitLab Windows pipeline
- Basic UI launches
- Benchmark framework established

## Supported-LTS foundation — 2026-11-17 UTC

The foundation branch targets `net10.0-windows`, pins SDK `10.0.404`, and provisions
the official Microsoft ZIP in the checkout only after SHA-512 verification.
The package remains framework-dependent; Windows Desktop Runtime 10 is required.

Local validation on Windows x64 used the pinned SDK and a workspace-only NuGet
feed containing the three exact Microsoft runtime packs requested by restore.
The normal online restore failed with `NU1301` because Windows Schannel could
not establish TLS under the execution identity. Python's certificate-validating
HTTPS client fetched the packages without changing system security settings.
This local-feed build is not evidence of a completed vulnerability audit.

- RID `win-x64`, Release, `SelfContained=false` restore: passed.
- Release build with `--no-restore`: passed, zero warnings and zero errors.
- Framework-dependent publish with `--no-restore`: passed; all five output files hashed.
- SDK bootstrap PowerShell syntax parse: passed. Its local execution is blocked
  by the existing script policy, which was left unchanged.
- Published package: window created and responding; loaded CoreCLR `10.0.15`
  from the workspace SDK; normal window close succeeded with exit code `0`.
  An initial single input-idle snapshot was too early; the bounded readiness
  check observed the window after 3.31 seconds.
- Automated test projects: none at this phase; no tests are claimed as passed.

The exact branch's required GitLab Windows pipeline must still pass before
feature development. Main remains unmerged. Synthetic RTMP, credential safety,
the replacement native UI, and fair OBS benchmarks remain separate gates.
