# Engine performance test

A developer and CI tool that measures the engine's video path with synthetic frames. It is not shipped to users.

```powershell
$env:PULSECAST_CAMERA_BACKEND = 'sim'
dotnet run -c Release --project tools/engine-perf -- artifacts/engine-perf 8
```

The arguments are the output folder and the measured seconds per scenario (default 8, about 30 seconds in total).

- `EngineAdapter.cs` holds every reference to engine code. Update it, and the project reference, when that code moves.
- The `engine-perf` job in `.github/workflows/windows-build.yml` writes a job summary and uploads `engine-perf.json`. It has no timing thresholds and cannot fail the workflow.
- CI numbers are for comparison between runs only. They do not represent performance on real laptop hardware.
