namespace PulseCast.App.Services;

/// <summary>User-facing encoder choice before capability resolution.</summary>
public static class EncoderLabels
{
    public const string Auto = "Auto";
    public const string Nvenc = "NVENC";
    public const string Qsv = "QSV";
    public const string Amf = "AMF";
    public const string X264 = "x264";

    public static readonly string[] AllSelectable =
    [
        Auto, Nvenc, Qsv, Amf, X264
    ];

    /// <summary>
    /// Blank/unknown persisted labels become x264 (not Auto). Explicit Auto is preserved.
    /// </summary>
    public static string NormalizeSaved(string? encoder)
    {
        if (string.IsNullOrWhiteSpace(encoder))
        {
            return X264;
        }

        var trimmed = encoder.Trim();
        foreach (var label in AllSelectable)
        {
            if (string.Equals(label, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                return label;
            }
        }

        return X264;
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
/// Capability-based encoder selection. Auto prefers NVENC → QSV → AMF → x264.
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

        var x264 = FfmpegProbe.SupportsVideoEncoder(probe, "libx264");
        list.Add(new EncoderCapability(
            EncoderLabels.X264,
            "libx264",
            x264,
            x264 ? "Probe listed libx264." : "libx264 not present in FFmpeg -encoders output."));
        return list;
    }

    /// <summary>
    /// Labels safe to show in UI as selectable hardware (plus Auto and x264 when available).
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

        if (!labels.Contains(EncoderLabels.X264, StringComparer.OrdinalIgnoreCase))
        {
            // Still show x264 as the documented compatibility target even if probe failed;
            // Start will fail with an explainable message if libx264 is truly missing.
            labels.Add(EncoderLabels.X264);
        }

        return labels;
    }

    public static EncoderSelectionResult Select(
        string requestedLabel,
        FfmpegProbeResult probe,
        bool allowFallback = true)
    {
        ArgumentNullException.ThrowIfNull(probe);
        // Blank/unknown → x264, not Auto (Auto must be chosen explicitly).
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

            var soft = Cap(EncoderLabels.X264);
            if (soft.Available || allowFallback)
            {
                return new EncoderSelectionResult(
                    requested,
                    EncoderLabels.X264,
                    "libx264",
                    FellBack: true,
                    Explanation: soft.Available
                        ? "Auto: no hardware encoder in probe; using x264 (libx264)."
                        : "Auto: no hardware encoder and libx264 missing from probe; forcing x264 label for explicit failure at encode init.",
                    caps);
            }

            return Fail(requested, caps, "Auto could not select any encoder.");
        }

        if (string.Equals(requested, EncoderLabels.X264, StringComparison.OrdinalIgnoreCase))
        {
            var soft = Cap(EncoderLabels.X264);
            if (soft.Available || allowFallback)
            {
                return new EncoderSelectionResult(
                    requested,
                    EncoderLabels.X264,
                    "libx264",
                    FellBack: !soft.Available,
                    Explanation: soft.Available
                        ? "Manual x264: libx264 available."
                        : "Manual x264 requested; libx264 not in probe (encode may fail).",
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
            var soft = Cap(EncoderLabels.X264);
            if (!soft.Available)
            {
                return Fail(
                    requested,
                    caps,
                    $"Manual {manual.Label} unavailable ({manual.Detail}); libx264 also unavailable ({soft.Detail}).");
            }

            return new EncoderSelectionResult(
                requested,
                EncoderLabels.X264,
                "libx264",
                FellBack: true,
                Explanation:
                    $"Manual {manual.Label} unavailable ({manual.Detail}); falling back to x264.",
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
