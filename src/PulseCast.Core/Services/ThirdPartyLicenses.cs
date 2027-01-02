using System.Text.Json;

namespace PulseCast.App.Services;

/// <summary>One open-source component and its full notice text.</summary>
public sealed record ThirdPartyNotice(string Name, string Version, string License, string Homepage, string Text)
{
    public string Title => string.IsNullOrEmpty(Version) ? Name : $"{Name} {Version}";

    /// <summary>Plain text for any UI to show.</summary>
    public string DisplayText => $"{Title}\nLicense: {License}\n{Homepage}\n\n{Text}".Replace("\r\n", "\n");
}

/// <summary>Everything a licenses view needs. Holds no UI types so WinForms and WPF share it.</summary>
public sealed record ThirdPartyLicenseCatalog(string Summary, string? SourceUrl, IReadOnlyList<ThirdPartyNotice> Notices);

public static class ThirdPartyLicenses
{
    public const string Title = "Open-source licenses";
    internal const string ToolchainNoticeFileName = "toolchain-runtime.txt";

    private sealed record Manifest(string Build, Component[] Components);
    private sealed record Component(string Id, string Name, string Version, string License, string Homepage, string Notice);

    private static readonly Lazy<(string Build, ThirdPartyNotice[] Notices)> Embedded = new(LoadEmbedded);

    public static string FfmpegBuild => Embedded.Value.Build;

    public static ThirdPartyLicenseCatalog Load(string? appBaseDirectory = null)
    {
        var (build, embedded) = Embedded.Value;
        var notices = new List<ThirdPartyNotice>(embedded);
        var bundle = Path.Combine(appBaseDirectory ?? AppContext.BaseDirectory, FfmpegLocator.BundleDirectoryName);

        if (!FfmpegLocator.TryResolveBundle(bundle, out _))
        {
            return new ThirdPartyLicenseCatalog(
                "This copy of PulseCast does not include FFmpeg. These notices cover the open-source components it uses and the FFmpeg build that the PulseCast installer includes.",
                null, notices);
        }

        string? sourceUrl = null;
        try
        {
            using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(bundle, FfmpegLocator.BundleManifestFileName)));
            var root = manifest.RootElement;
            if (root.TryGetProperty("sourceUrl", out var url) && url.ValueKind == JsonValueKind.String &&
                Uri.TryCreate(url.GetString(), UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
            {
                sourceUrl = uri.AbsoluteUri;
            }

            if (root.GetProperty("files").TryGetProperty(ToolchainNoticeFileName, out _))
            {
                notices.Add(new ThirdPartyNotice("Compiler runtime libraries", "", "See the notices below",
                    "https://www.mingw-w64.org", File.ReadAllText(Path.Combine(bundle, ToolchainNoticeFileName))));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
                                       or KeyNotFoundException or InvalidOperationException)
        {
            // The embedded notices still apply.
        }

        var summary = $"PulseCast includes FFmpeg build {build}, licensed under the GNU LGPL version 3 or later. " +
                      "This software is based in part on the work of the Independent JPEG Group.";
        if (sourceUrl is not null)
        {
            summary += $" Source code for this build: {sourceUrl}";
        }

        return new ThirdPartyLicenseCatalog(summary, sourceUrl, notices);
    }

    private static (string, ThirdPartyNotice[]) LoadEmbedded()
    {
        var manifest = JsonSerializer.Deserialize<Manifest>(Read("ffmpeg-components.json"),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        return (manifest.Build, manifest.Components
            .Select(c => new ThirdPartyNotice(c.Name, c.Version, c.License, c.Homepage, Read(c.Notice)))
            // Keep in step with the packages in PulseCast.Core.csproj.
            .Append(new ThirdPartyNotice("QRCoder", "1.10.0", "MIT", "https://github.com/Shane32/QRCoder", Read("qrcoder.txt")))
            .Append(new ThirdPartyNotice("Velopack", "1.2.161", "MIT", "https://github.com/velopack/velopack", Read("velopack.txt")))
            .Append(new ThirdPartyNotice(".NET runtime", Environment.Version.ToString(3), "MIT", "https://github.com/dotnet/runtime", Read("dotnet-runtime.txt")))
            .Append(new ThirdPartyNotice(".NET desktop runtime", Environment.Version.ToString(3), "MIT", "https://github.com/dotnet/wpf", Read("dotnet-desktop.txt")))
            .ToArray());
    }

    private static string Read(string name)
    {
        using var stream = typeof(ThirdPartyLicenses).Assembly.GetManifestResourceStream("Licenses." + name)
                           ?? throw new InvalidOperationException($"Missing license resource {name}.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
