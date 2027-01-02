using System.Globalization;

namespace PulseCast.App.Capture.Camera;

/// <summary>Builds one distinct picker label per mode of a device.</summary>
internal static class CameraModeLabels
{
    public static IReadOnlyList<string> Build(IReadOnlyList<CameraCaptureMode> modes)
    {
        var labels = modes.Select(mode => mode.DisplayLabel).ToArray();
        foreach (var group in Enumerable.Range(0, modes.Count).GroupBy(i => labels[i]).ToArray())
        {
            var members = group.ToArray();
            if (members.Length < 2)
            {
                continue;
            }

            var ratesDiffer = members.Select(i => Rate(modes[i])).Distinct().Count() > 1;
            var formatsDiffer = members.Select(i => modes[i].BasicFormatLabel).Distinct().Count() > 1;
            foreach (var i in members)
            {
                var mode = modes[i];
                var label = ratesDiffer
                    ? $"{mode.SizeLabel} · {Rate(mode).ToString("0.##", CultureInfo.InvariantCulture)} fps"
                    : mode.DisplayLabel;
                labels[i] = formatsDiffer ? $"{label} ({mode.BasicFormatLabel})" : label;
            }
        }

        // Rates too close to show, or formats with the same name, get a number.
        var used = new HashSet<string>(labels, StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < labels.Length; i++)
        {
            if (seen.Add(labels[i]))
            {
                continue;
            }

            var number = 2;
            while (!used.Add($"{labels[i]} #{number}"))
            {
                number++;
            }

            labels[i] = $"{labels[i]} #{number}";
        }

        return labels;
    }

    private static double Rate(CameraCaptureMode mode)
    {
        var (numerator, denominator) = mode.CaptureFrameRate;
        return Math.Round((double)numerator / denominator, 2);
    }
}
