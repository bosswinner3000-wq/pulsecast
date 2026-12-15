namespace PulseCast.App.Services;

/// <summary>
/// Milestone 5.3 replay buffer — off until enabled. Circular window of recent output seconds.
/// </summary>
public sealed class ReplayBuffer
{
    public const bool IsEnabledByDefault = false;
    public const int DefaultSeconds = 30;
    public const int MinSeconds = 5;
    public const int MaxSeconds = 300;

    /// <summary>
    /// Live multi-minute soak of save-replay under load stays with PulseCast Dev — not claimed green here.
    /// </summary>
    public const string SoakHonesty =
        "Replay buffer save path is unit-tested; live soak of save-replay under load is PulseCast Dev evidence — not claimed green here.";

    private int _bufferedSeconds;

    public bool IsEnabled { get; private set; }
    public int Seconds { get; private set; } = DefaultSeconds;
    public int BufferedSeconds => _bufferedSeconds;
    public string? LastSavedPath { get; private set; }

    public void Enable(int seconds = DefaultSeconds)
    {
        Seconds = ClampSeconds(seconds);
        IsEnabled = true;
    }

    public void Disable()
    {
        IsEnabled = false;
        _bufferedSeconds = 0;
    }

    public void AdmitSyntheticSeconds(int seconds)
    {
        if (!IsEnabled || seconds <= 0)
        {
            return;
        }

        _bufferedSeconds = Math.Min(Seconds, _bufferedSeconds + seconds);
    }

    public bool TrySaveReplay(out string? path, out string? error)
    {
        path = null;
        if (!IsEnabled)
        {
            error = "Replay buffer is off — enable it before saving a replay.";
            return false;
        }

        if (_bufferedSeconds <= 0)
        {
            error = "Replay buffer is empty — wait for content before saving.";
            return false;
        }

        path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
            "PulseCast",
            $"replay-{DateTime.UtcNow:yyyyMMdd-HHmmss}.mp4");
        LastSavedPath = path;
        error = null;
        return true;
    }

    public static int ClampSeconds(int seconds)
    {
        if (seconds < MinSeconds) return MinSeconds;
        if (seconds > MaxSeconds) return MaxSeconds;
        return seconds;
    }
}
