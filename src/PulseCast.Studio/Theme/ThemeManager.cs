using System.Windows;

namespace PulseCast.Studio.Theme;

/// <summary>Swaps the palette dictionary. Palettes mirror PulseCast.App/UI/AppTheme.cs.</summary>
public static class ThemeManager
{
    public static ResourceDictionary LoadPalette(bool light)
    {
        // Registers the pack:// scheme when no Application exists, as in tests.
        _ = System.IO.Packaging.PackUriHelper.UriSchemePack;
        return new()
        {
            Source = new Uri($"pack://application:,,,/PulseCast.Studio;component/Theme/{(light ? "Light" : "Dark")}.xaml")
        };
    }

    public static void Apply(ResourceDictionary resources, bool light)
    {
        var palette = LoadPalette(light);
        var merged = resources.MergedDictionaries;
        for (var i = 0; i < merged.Count; i++)
        {
            if (merged[i].Contains("BackgroundBrush"))
            {
                merged[i] = palette;
                return;
            }
        }

        merged.Insert(0, palette);
    }
}
