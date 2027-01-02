using System.Text.Json.Nodes;

namespace PulseCast.App.Services;

/// <summary>The PulseCast versions an extension says it supports, both ends included.</summary>
internal sealed record ExtensionCompatibility(string Name, string? MinAppVersion, string? MaxAppVersion);

internal sealed record CompatibilityResult(bool Allowed, string? Reason)
{
    public static readonly CompatibilityResult Ok = new(true, null);
}

/// <summary>Decides whether an extension or settings file fits this build. See docs/MILESTONE-6.2.md.</summary>
internal static class CompatibilityPolicy
{
    internal const string SettingsVersionProperty = "SettingsVersion";

    /// <summary>Newest settings format this build reads. Files without the property are format 1.</summary>
    internal const int SettingsVersion = 1;

    public static Version AppVersion => Normalize(typeof(CompatibilityPolicy).Assembly.GetName().Version ?? new Version(0, 0, 0));

    public static CompatibilityResult CheckExtension(ExtensionCompatibility extension, Version appVersion, bool safeMode)
    {
        var name = string.IsNullOrWhiteSpace(extension.Name) ? "This extension" : extension.Name.Trim();
        if (safeMode)
        {
            return Refuse($"{name} is off because PulseCast is in Safe Mode.");
        }

        if (!TryParse(extension.MinAppVersion, out var min) || !TryParse(extension.MaxAppVersion, out var max) || min > max)
        {
            return Refuse($"{name} wasn't loaded because it doesn't say which PulseCast versions it works with.");
        }

        var app = Normalize(appVersion);
        if (app < min)
        {
            return Refuse($"{name} wasn't loaded because it needs PulseCast {min} or newer. You have {app}.");
        }

        return app > max
            ? Refuse($"{name} wasn't loaded because it was made for PulseCast {max} or older. You have {app}. Get a newer copy of the extension.")
            : CompatibilityResult.Ok;
    }

    /// <summary>False when the settings were written in a newer or unreadable format.</summary>
    public static bool CanReadSettings(JsonObject settings)
    {
        foreach (var (key, value) in settings)
        {
            if (string.Equals(key, SettingsVersionProperty, StringComparison.OrdinalIgnoreCase))
            {
                return value is JsonValue v && v.TryGetValue<int>(out var version) && version >= 1 && version <= SettingsVersion;
            }
        }

        return true;
    }

    private static CompatibilityResult Refuse(string reason) => new(false, reason);

    private static bool TryParse(string? text, out Version version)
    {
        version = new Version(0, 0, 0);
        var core = text?.Trim().Split('-', '+')[0];
        if (!Version.TryParse(core, out var parsed)) return false;
        version = Normalize(parsed);
        return true;
    }

    private static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));
}
