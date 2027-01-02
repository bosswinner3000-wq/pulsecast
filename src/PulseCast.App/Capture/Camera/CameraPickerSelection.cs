namespace PulseCast.App.Capture.Camera;

/// <summary>
/// CAMERA / CAMERA MODE combo restore rules for hot-plug refreshes.
/// Keeps explicit (none) and a still-advertised user mode instead of resetting.
/// </summary>
public static class CameraPickerSelection
{
    /// <summary>
    /// Index in a combo whose item 0 is (none) and items 1..n are <paramref name="deviceIds"/>.
    /// </summary>
    public static int DeviceIndexAfterRefresh(
        bool previousWasExplicitNone,
        string? previousDeviceId,
        IReadOnlyList<string> deviceIds)
    {
        ArgumentNullException.ThrowIfNull(deviceIds);

        if (previousWasExplicitNone)
        {
            return 0;
        }

        if (!string.IsNullOrEmpty(previousDeviceId))
        {
            for (var i = 0; i < deviceIds.Count; i++)
            {
                if (string.Equals(deviceIds[i], previousDeviceId, StringComparison.Ordinal))
                {
                    return i + 1;
                }
            }

            return 0;
        }

        return deviceIds.Count > 0 ? 1 : 0;
    }

    /// <summary>
    /// Mode combo index: remembered label when the device still reports it, otherwise AutoPick.
    /// </summary>
    public static int ModeIndexAfterRefresh(
        IReadOnlyList<CameraCaptureMode> modes,
        string? rememberedLabel)
    {
        ArgumentNullException.ThrowIfNull(modes);
        if (modes.Count == 0)
        {
            return 0;
        }

        if (!string.IsNullOrWhiteSpace(rememberedLabel))
        {
            for (var i = 0; i < modes.Count; i++)
            {
                if (string.Equals(modes[i].IdentityKey, rememberedLabel, StringComparison.Ordinal)
                    || string.Equals(modes[i].DisplayLabel, rememberedLabel, StringComparison.Ordinal))
                {
                    return i;
                }
            }
        }

        var auto = CameraCaptureMode.AutoPick(modes);
        for (var i = 0; i < modes.Count; i++)
        {
            if (string.Equals(modes[i].IdentityKey, auto.IdentityKey, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return 0;
    }
}
