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
        Border: Color.FromArgb(100, 120, 130),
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
        // Deep enough for ≥4.5:1 on Elevated (health / accent labels at 8pt bold).
        Accent: Color.FromArgb(0, 110, 104),
        AccentText: Color.FromArgb(255, 255, 255),
        Input: Color.FromArgb(248, 251, 251),
        Border: Color.FromArgb(120, 135, 140),
        Preview: Color.FromArgb(232, 239, 241),
        Danger: Color.FromArgb(168, 45, 45),
        DangerText: Color.FromArgb(255, 255, 255),
        Live: Color.FromArgb(0, 110, 104),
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

    /// <summary>WCAG 2.x non-text contrast for UI components (borders, icons).</summary>
    public static bool MeetsNonTextContrast(Color foreground, Color background)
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
        else if (control is ComboBox comboBox)
        {
            comboBox.FlatStyle = FlatStyle.Flat;
        }
    }

    public static void StyleCheckBox(CheckBox checkBox, ThemeColors theme)
    {
        checkBox.BackColor = Color.Transparent;
        checkBox.ForeColor = checkBox.Tag as string == "muted" ? theme.Muted : theme.Foreground;
    }

    public static void StyleTrackBar(TrackBar trackBar, ThemeColors theme)
    {
        trackBar.BackColor = theme.Surface;
        trackBar.ForeColor = theme.Foreground;
    }

    public static void StyleMeter(ProgressBar meter, ThemeColors theme)
    {
        meter.BackColor = theme.Elevated;
        meter.ForeColor = theme.Accent;
    }

    public static void ApplyForm(Form form, ThemeColors theme)
    {
        form.Icon = BrandLogo.WindowIcon;
        form.BackColor = theme.Background;
        form.ForeColor = theme.Foreground;
        foreach (Control child in form.Controls)
        {
            ApplyToControl(child, theme);
        }
    }

    public static void ApplyToControl(Control control, ThemeColors theme)
    {
        var role = control.Tag as string;

        if (control is Label label)
        {
            if (role == "live")
            {
                label.BackColor = theme.Live;
                label.ForeColor = theme.LiveText;
                label.Padding = new Padding(SpaceSm, SpaceXs, SpaceSm, SpaceXs);
            }
            else
            {
                label.BackColor = Color.Transparent;
                label.ForeColor = role switch
                {
                    "muted" => theme.Muted,
                    "accent" => theme.Accent,
                    _ => theme.Foreground
                };
            }
        }
        else if (control is Button button)
        {
            StyleButton(button, theme, role ?? "secondary");
        }
        else if (control is TextBox or ComboBox or NumericUpDown or ListBox)
        {
            StyleInput(control, theme);
        }
        else if (control is CheckBox checkBox)
        {
            StyleCheckBox(checkBox, theme);
        }
        else if (control is TrackBar trackBar)
        {
            StyleTrackBar(trackBar, theme);
        }
        else if (control is ProgressBar meter)
        {
            StyleMeter(meter, theme);
        }
        else if (control is Panel)
        {
            control.BackColor = role switch
            {
                "surface" => theme.Surface,
                "elevated" => theme.Elevated,
                "preview" => theme.Preview,
                _ => theme.Background
            };
        }

        foreach (Control child in control.Controls)
        {
            ApplyToControl(child, theme);
        }
    }
}
