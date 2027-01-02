using System.Text;
using System.Text.RegularExpressions;

namespace PulseCast.App.Branding;

/// <summary>PulseCast logo files from <c>assets/brand</c>, embedded so every UI reads the same artwork.</summary>
public static class BrandAssets
{
    public const string Icon = "pulsecast.ico";
    public const string MarkSvg = "pulsecast-mark.svg";
    public const string SmallMarkSvg = "pulsecast-mark-small.svg";
    public const string MarkPng = "pulsecast-mark-128.png";
    public const string FaviconPng = "pulsecast-mark-32.png";

    private static readonly Lazy<string> FaviconLink = new(() =>
        $"<link rel=\"icon\" type=\"image/png\" sizes=\"32x32\" href=\"{DataUri(FaviconPng, "image/png")}\" />");

    private static readonly Lazy<string> InlineMark = new(() =>
    {
        var svg = Encoding.UTF8.GetString(Read(SmallMarkSvg)).Trim();
        svg = Regex.Replace(svg, "<title>.*?</title>", "");
        svg = Regex.Replace(svg, @"\s*\n\s*", "");
        // Decorative: the heading text beside it already names PulseCast.
        return svg.Replace(
            "width=\"64\" height=\"64\" role=\"img\" aria-label=\"PulseCast\"",
            "class=\"brand-mark\" width=\"28\" height=\"28\" aria-hidden=\"true\" focusable=\"false\" style=\"vertical-align:-6px;margin-right:10px\"");
    });

    public static byte[] Read(string name)
    {
        using var stream = typeof(BrandAssets).Assembly.GetManifestResourceStream("Brand." + name)
            ?? throw new FileNotFoundException($"Brand asset '{name}' is not embedded.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    /// <summary>Adds the favicon and puts the logo inside the page's first heading. Works offline.</summary>
    public static string BrandPage(string html)
    {
        ArgumentNullException.ThrowIfNull(html);
        html = html.Replace("<link rel=\"icon\" href=\"data:,\" />", "");
        html = InsertAfter(html, "<head>", "\n  " + FaviconLink.Value);
        return InsertAfter(html, "<h1>", InlineMark.Value);
    }

    private static string DataUri(string name, string type) => $"data:{type};base64,{Convert.ToBase64String(Read(name))}";

    private static string InsertAfter(string html, string tag, string content)
    {
        var at = html.IndexOf(tag, StringComparison.Ordinal);
        return at < 0 ? html : html.Insert(at + tag.Length, content);
    }
}
