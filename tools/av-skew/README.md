# A/V skew tooling (Milestone 1.3 / #5)

Smallest honest measurement for the predeclared sync bound:

- Absolute skew ≤ **50 ms** after ≤ **5 s** settling
- Initial→final skew change ≤ **10 ms** over a 60-minute soak

## Pieces

| Tool | Role |
| --- | --- |
| `PulseCast.AvSkew` | Peak detect + pair + evaluate |
| `PulseCast.AvSkew.FlashBeep` | WinForms white flash + 1 kHz beep marker source |
| `PulseCast.AvSkew.Analyzer` | CLI: ffmpeg extract → skew report JSON |
| `Invoke-AvSkewSoak.ps1` | Build + operator run order |

## Quick use

```powershell
dotnet test .\tests\PulseCast.AvSkew.Tests\PulseCast.AvSkew.Tests.csproj -c Release
dotnet run --project .\tools\av-skew\PulseCast.AvSkew.FlashBeep -c Release -- --interval-sec 60 --duration-sec 3600
dotnet run --project .\tools\av-skew\PulseCast.AvSkew.Analyzer -c Release -- analyze --input .\recording.mp4 --out .\av-sync-60min-report.json
```

CI runs the unit tests automatically (Test.Sdk discovery). Hardware soak is operator/Dell-only.
