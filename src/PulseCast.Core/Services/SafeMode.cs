using PulseCast.App.Models;

namespace PulseCast.App.Services;

/// <summary>
/// One launch with extensions, cameras, extras, and updates off. Saved settings and keys are
/// read but never written, so the next normal launch finds them unchanged.
/// </summary>
internal static class SafeMode
{
    internal const string MarkerFileName = "startup-attempts.txt";
    internal const int FailedStartsBeforeSafeMode = 2;
    internal const string Status = "Safe Mode is on. Cameras, extras, and updates are off, and changes aren't saved.";
    internal const string ReadOnlyNotice = "Changes aren't saved in Safe Mode.";

    private static string? _marker;

    public static bool IsActive { get; internal set; } // set directly only to protect a pending settings restore

    public static bool ExtensionsEnabled => !IsActive;

    /// <summary>
    /// Call once before settings are read. Turns Safe Mode on when the user asked for it or the
    /// last launches never reached <see cref="MarkStarted"/>.
    /// </summary>
    public static bool Begin(string stateDirectory, bool requested)
    {
        var failed = 0;
        try
        {
            _marker = Path.Combine(stateDirectory, MarkerFileName);
            if (File.Exists(_marker)) int.TryParse(File.ReadAllText(_marker), out failed);
            Directory.CreateDirectory(stateDirectory);
            File.WriteAllText(_marker, Math.Min(failed + 1, 99).ToString());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        IsActive = requested || failed >= FailedStartsBeforeSafeMode;
        return IsActive;
    }

    /// <summary>Call once the main window is up.</summary>
    public static void MarkStarted()
    {
        try
        {
            if (_marker is not null) File.Delete(_marker);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Turns off optional features in memory. Destination, keys, and TLS stay as saved.</summary>
    public static void Simplify(StreamPreferences preferences)
    {
        preferences.Encoder = EncoderLabels.Auto;
        preferences.AlsoSendTo = DualOutput.Off;
        preferences.ReplayBufferEnabled = false;
        preferences.VirtualCameraEnabled = false;
        preferences.StudioModeEnabled = false;
        // Volumes and mutes stay, so a muted microphone never opens by surprise.
        if (preferences.Sound is { } sound) preferences.Sound = sound with { MicrophoneId = null };
    }
}
