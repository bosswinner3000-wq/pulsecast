using System.Drawing;

namespace PulseCast.App.UI;

/// <summary>
/// Milestone 5.5 desktop design system: dark-teal PulseCast identity, shared spacing,
/// and WCAG AA–oriented contrast pairs for dark and light themes.
/// </summary>
public sealed record ThemeColors(
    Color Background,
    Color Surface,
    Color Elevated,
    Color Foreground,
    Color Muted,
    Color Accent,
    Color AccentText,
    Color Input,
    Color Border,
    Color Preview,
    Color Danger,
    Color DangerText,
    Color Live,
    Color LiveText);

public static class AppTheme
{
    public const int SpaceXs = 4;
    public const int SpaceSm = 8;
    public const int SpaceMd = 12;
    public const int SpaceLg = 18;
    public const int SpaceXl = 22;

    public const int HeaderHeight = 72;
    public const float PreviewRowPercent = 68F;
    public const float WorkspaceRowPercent = 20F;
    public const float ActivityRowPercent = 12F;

    public const string FontFamily = "Segoe UI";

    public static ThemeColors Dark { get; } = new(
        Background: Color.FromArgb(17, 24, 31),
        Surface: Color.FromArgb(25, 35, 44),
        Elevated: Color.FromArgb(33, 46, 57),
        Foreground: Color.FromArgb(235, 242, 246),
        Muted: Color.FromArgb(157, 174, 185),
        Accent: Color.FromArgb(51, 211, 192),
        AccentText: Color.FromArgb(8, 34, 35),
        Input: Color.FromArgb(15, 23, 30),
        Border: Color.FromArgb(54, 71, 83),
        Preview: Color.FromArgb(11, 17, 22),
        Danger: Color.FromArgb(176, 66, 66),
        DangerText: Color.FromArgb(255, 245, 245),
        Live: Color.FromArgb(51, 211, 192),
        LiveText: Color.FromArgb(8, 34, 35));

    public static ThemeColors Light { get; } = new(
        Background: Color.FromArgb(241, 246, 247),
        Surface: Color.FromArgb(255, 255, 255),
        Elevated: Color.FromArgb(232, 240, 242),
        Foreground: Color.FromArgb(22, 39, 45),
        Muted: Color.FromArgb(87, 107, 116),
        Accent: Color.FromArgb(0, 126, 119),
        AccentText: Color.FromArgb(255, 255, 255),
        Input: Color.FromArgb(248, 251, 251),
        Border: Color.FromArgb(205, 219, 222),
        Preview: Color.FromArgb(232, 239, 241),
        Danger: Color.FromArgb(168, 45, 45),
        DangerText: Color.FromArgb(255, 255, 255),
        Live: Color.FromArgb(0, 126, 119),
        LiveText: Color.FromArgb(255, 255, 255));

    public static ThemeColors Current(bool light) => light ? Light : Dark;

    public static Padding CardPadding { get; } = new(SpaceLg);

    public static Padding RootPadding { get; } = new(SpaceXl);

    /// <summary>Relative luminance per WCAG 2.x (sRGB).</summary>
    public static double RelativeLuminance(Color color)
    {
        static double Channel(int component)
        {
            var c = component / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);
    }

    public static double ContrastRatio(Color foreground, Color background)
    {
        var l1 = RelativeLuminance(foreground);
        var l2 = RelativeLuminance(background);
        var lighter = Math.Max(l1, l2);
        var darker = Math.Min(l1, l2);
        return (lighter + 0.05) / (darker + 0.05);
    }

    public static bool MeetsAaNormalText(Color foreground, Color background)
        => ContrastRatio(foreground, background) >= 4.5;

    public static bool MeetsAaLargeText(Color foreground, Color background)
        => ContrastRatio(foreground, background) >= 3.0;
}
