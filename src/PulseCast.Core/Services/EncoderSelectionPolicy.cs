namespace PulseCast.App.Services;

/// <summary>User-facing encoder choice before capability resolution.</summary>
public static class EncoderLabels
{
    public const string Auto = "Auto";
    public const string Nvenc = "NVENC";
    public const string Qsv = "QSV";
    public const string Amf = "AMF";
    /// <summary>Windows Media Foundation software encoder, the fallback for every other choice.</summary>
    public const string Windows = "Windows";

    /// <summary>FFmpeg id behind <see cref="Windows"/>. Available in LGPL FFmpeg builds.</summary>
    public const string FallbackFfmpegId = "h264_mf";

    public const string FallbackUnavailableHelp =
        "The Windows video encoder isn't available on this PC. On Windows N editions, add the Media Feature Pack in Windows Settings under Optional features, then restart.";

    public static readonly string[] AllSelectable =
    [
        Auto, Nvenc, Qsv, Amf, Windows
    ];

    /// <summary>
    /// Blank/unknown persisted labels, including the retired "x264", become Windows (not Auto). Explicit Auto is preserved.
    /// </summary>
    public static string NormalizeSaved(string? encoder)
    {
        if (string.IsNullOrWhiteSpace(encoder))
        {
            return Windows;
        }

        var trimmed = encoder.Trim();
        foreach (var label in AllSelectable)
        {
            if (string.Equals(label, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                return label;
            }
        }

        return Windows;
    }
}

public sealed record EncoderCapability(
    string Label,
    string FfmpegId,
    bool Available,
    string Detail);

public sealed record EncoderSelectionResult(
    string RequestedLabel,
    string SelectedLabel,
    string FfmpegId,
    bool FellBack,
    string Explanation,
    IReadOnlyList<EncoderCapability> Capabilities);

/// <summary>
/// Capability-based encoder selection. Auto prefers NVENC → QSV → AMF → Windows.
/// Manual selection fails closed unless <paramref name="allowFallback"/> is true.
/// Never marks an encoder Available unless the FFmpeg probe listed its id
/// (and, when runtime-verified, passed a short lavfi encode).
/// </summary>
public static class EncoderSelectionPolicy
{
    private static readonly (string Label, string FfmpegId)[] HardwarePreference =
    [
        (EncoderLabels.Nvenc, "h264_nvenc"),
        (EncoderLabels.Qsv, "h264_qsv"),
        (EncoderLabels.Amf, "h264_amf")
    ];

    public static IReadOnlyList<EncoderCapability> BuildCapabilities(FfmpegProbeResult probe)
    {
        ArgumentNullException.ThrowIfNull(probe);

        var list = new List<EncoderCapability>(4);
        foreach (var (label, id) in HardwarePreference)
        {
            var ok = FfmpegProbe.SupportsVideoEncoder(probe, id);
            list.Add(new EncoderCapability(
                label,
                id,
                ok,
                ok
                    ? $"Probe listed {id} (runtime-verified when probe used verifyHardwareRuntime)."
                    : $"{id} not present in FFmpeg probe (missing from -encoders or runtime encode failed)."));
        }

        var windows = FfmpegProbe.SupportsVideoEncoder(probe, EncoderLabels.FallbackFfmpegId);
        list.Add(new EncoderCapability(
            EncoderLabels.Windows,
            EncoderLabels.FallbackFfmpegId,
            windows,
            windows ? "Probe listed h264_mf." : "h264_mf not present in FFmpeg probe (missing from -encoders or runtime encode failed)."));
        return list;
    }

    /// <summary>
    /// Labels safe to show in UI as selectable hardware (plus Auto and Windows when available).
    /// Unsupported HW is omitted so we never advertise it.
    /// </summary>
    public static IReadOnlyList<string> AdvertisedLabels(FfmpegProbeResult probe)
    {
        var caps = BuildCapabilities(probe);
        var labels = new List<string> { EncoderLabels.Auto };
        foreach (var cap in caps)
        {
            if (cap.Available)
            {
                labels.Add(cap.Label);
            }
        }

        if (!labels.Contains(EncoderLabels.Windows, StringComparer.OrdinalIgnoreCase))
        {
            // Still show Windows as the documented compatibility target even if probe failed;
            // Start will fail with an explainable message if h264_mf is truly missing.
            labels.Add(EncoderLabels.Windows);
        }

        return labels;
    }

    public static EncoderSelectionResult Select(
        string requestedLabel,
        FfmpegProbeResult probe,
        bool allowFallback = true)
    {
        ArgumentNullException.ThrowIfNull(probe);
        if (!probe.FallbackRuntimeFailed)
        {
            return SelectCore(requestedLabel, probe, allowFallback);
        }

        // The build has h264_mf but this PC cannot run it, so launching would only fail later.
        var result = SelectCore(requestedLabel, probe, allowFallback: false);
        return string.IsNullOrEmpty(result.FfmpegId) &&
               (allowFallback || result.RequestedLabel is EncoderLabels.Auto or EncoderLabels.Windows)
            ? result with { Explanation = EncoderLabels.FallbackUnavailableHelp }
            : result;
    }

    private static EncoderSelectionResult SelectCore(
        string requestedLabel,
        FfmpegProbeResult probe,
        bool allowFallback)
    {
        // Blank/unknown → Windows, not Auto (Auto must be chosen explicitly).
        var requested = EncoderLabels.NormalizeSaved(requestedLabel);
        var caps = BuildCapabilities(probe);
        EncoderCapability Cap(string label) =>
            caps.First(c => string.Equals(c.Label, label, StringComparison.OrdinalIgnoreCase));

        if (string.Equals(requested, EncoderLabels.Auto, StringComparison.OrdinalIgnoreCase))
        {
            foreach (var (label, _) in HardwarePreference)
            {
                var cap = Cap(label);
                if (cap.Available)
                {
                    return new EncoderSelectionResult(
                        requested,
                        cap.Label,
                        cap.FfmpegId,
                        FellBack: false,
                        Explanation: $"Auto selected {cap.Label} ({cap.FfmpegId}): {cap.Detail}",
                        caps);
                }
            }

            var soft = Cap(EncoderLabels.Windows);
            if (soft.Available || allowFallback)
            {
                return new EncoderSelectionResult(
                    requested,
                    EncoderLabels.Windows,
                    EncoderLabels.FallbackFfmpegId,
                    FellBack: true,
                    Explanation: soft.Available
                        ? "Auto: no hardware encoder in probe; using Windows (h264_mf)."
                        : "Auto: no hardware encoder and h264_mf missing from probe; forcing Windows label for explicit failure at encode init.",
                    caps);
            }

            return Fail(requested, caps, "Auto could not select any encoder.");
        }

        if (string.Equals(requested, EncoderLabels.Windows, StringComparison.OrdinalIgnoreCase))
        {
            var soft = Cap(EncoderLabels.Windows);
            if (soft.Available || allowFallback)
            {
                return new EncoderSelectionResult(
                    requested,
                    EncoderLabels.Windows,
                    EncoderLabels.FallbackFfmpegId,
                    FellBack: !soft.Available,
                    Explanation: soft.Available
                        ? "Manual Windows: h264_mf available."
                        : "Manual Windows requested; h264_mf not in probe (encode may fail).",
                    caps);
            }

            return Fail(requested, caps, soft.Detail);
        }

        var manual = caps.FirstOrDefault(c =>
            string.Equals(c.Label, requested, StringComparison.OrdinalIgnoreCase));
        if (manual is null)
        {
            return Fail(requested, caps, $"Unknown encoder '{requested}'.");
        }

        if (manual.Available)
        {
            return new EncoderSelectionResult(
                requested,
                manual.Label,
                manual.FfmpegId,
                FellBack: false,
                Explanation: $"Manual {manual.Label}: {manual.Detail}",
                caps);
        }

        if (allowFallback)
        {
            var soft = Cap(EncoderLabels.Windows);
            if (!soft.Available)
            {
                return Fail(
                    requested,
                    caps,
                    $"Manual {manual.Label} unavailable ({manual.Detail}); h264_mf also unavailable ({soft.Detail}).");
            }

            return new EncoderSelectionResult(
                requested,
                EncoderLabels.Windows,
                EncoderLabels.FallbackFfmpegId,
                FellBack: true,
                Explanation:
                    $"Manual {manual.Label} unavailable ({manual.Detail}); falling back to Windows.",
                caps);
        }

        return Fail(requested, caps, $"Manual {manual.Label} unavailable: {manual.Detail}");
    }

    private static EncoderSelectionResult Fail(
        string requested,
        IReadOnlyList<EncoderCapability> caps,
        string reason)
        => new(
            requested,
            string.Empty,
            string.Empty,
            FellBack: false,
            Explanation: reason,
            caps);
}
