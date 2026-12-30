using System.Drawing;
using System.Windows.Forms;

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
    /// <summary>Preview stays dominant; workspace gets enough height for short laptops.</summary>
    public const float PreviewRowPercent = 62F;
    public const float WorkspaceRowPercent = 26F;
    public const float ActivityRowPercent = 12F;

    public const string FontFamily = "Segoe UI";

    public static Size PrimaryButtonMinSize { get; } = new(168, 44);
    public static Size SecondaryButtonMinSize { get; } = new(96, 36);
    public static Size DangerButtonMinSize { get; } = new(96, 44);
    public static Padding ActivityPadding { get; } = new(SpaceMd, SpaceSm, SpaceMd, SpaceSm);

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

    public static void StyleButton(Button button, ThemeColors theme, string role)
    {
        button.UseVisualStyleBackColor = false;
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderColor = theme.Border;
        button.FlatAppearance.BorderSize = role is "primary" or "danger" ? 0 : 1;
        button.BackColor = role switch
        {
            "primary" => theme.Accent,
            "danger" => theme.Danger,
            _ => theme.Elevated
        };
        button.ForeColor = role switch
        {
            "primary" => theme.AccentText,
            "danger" => theme.DangerText,
            _ => theme.Foreground
        };
    }

    public static void StyleInput(Control control, ThemeColors theme)
    {
        control.BackColor = theme.Input;
        control.ForeColor = theme.Foreground;
        if (control is TextBox textBox)
        {
            textBox.BorderStyle = BorderStyle.FixedSingle;
        }
    }
}
