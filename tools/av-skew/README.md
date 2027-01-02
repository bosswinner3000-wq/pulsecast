# A/V skew tooling (Milestone 1.3 / #5 + 4.2 filter probe)

Smallest honest measurement for the predeclared sync bound:

- Absolute skew ≤ **50 ms** after ≤ **5 s** settling
- Initial→final skew change (drift) ≤ **33 ms** (one frame @ 30 fps) over a 60-minute soak

## Pieces

| Tool | Role |
| --- | --- |
| `PulseCast.AvSkew` | Peak detect + pair + evaluate |
| `FilterSyncCompare` | Milestone 4.2: compare filters-off vs filters-on reports with the same targets |
| `PulseCast.AvSkew.FlashBeep` | WinForms white flash + 1 kHz beep marker source |
| `PulseCast.AvSkew.Analyzer` | CLI: ffmpeg extract → skew report JSON |
| `Invoke-AvSkewSoak.ps1` | Build + operator run order |

## Quick use

```powershell
dotnet test .\tests\PulseCast.AvSkew.Tests\PulseCast.AvSkew.Tests.csproj -c Release
dotnet run --project .\tools\av-skew\PulseCast.AvSkew.FlashBeep -c Release -- --interval-sec 60 --duration-sec 3600
dotnet run --project .\tools\av-skew\PulseCast.AvSkew.FlashBeep -c Release -- --fullscreen --interval-sec 60 --duration-sec 3600
dotnet run --project .\tools\av-skew\PulseCast.AvSkew.Analyzer -c Release -- analyze --input .\recording.mp4 --out .\av-sync-60min-report.json
```

Detection: flash = rolling-baseline luma jump (not absolute 0.75); beep = 1 kHz Goertzel magnitude well above the preceding 0.4 s, timed where it reaches half its peak. Audio that starts after the video is padded so both share one origin. Use `--fullscreen` when the capture crop would otherwise dilute a windowed flash.

## Milestone 4.2 — filters on / off

Reuse the same flash/beep path; do not invent skew from filter delay tables.

1. Capture a short (or soak) receiver recording with **Reduce noise / EQ / Compressor off**.
2. Capture again with the built-in filters **on** (no manual Advanced offset).
3. Analyze each recording with `PulseCast.AvSkew.Analyzer`.
4. Compare with `FilterSyncCompare.Compare(filtersOffSamples, filtersOnSamples)` — both legs must stay within the 1.3 abs/Δ bounds for a PASS summary.

Hardware soak / Dell evidence is operator-owned (PulseCast Dev). Unit tests cover the compare helper only.

CI runs the unit tests automatically (Test.Sdk discovery). Hardware soak is operator/Dell-only.
