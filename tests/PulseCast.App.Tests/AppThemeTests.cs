using System.Drawing;
using PulseCast.App.UI;
using Xunit;

namespace PulseCast.App.Tests;

public class AppThemeTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Theme_MeetsAaContrast_ForBodyAndAccentPairs(bool light)
    {
        var theme = AppTheme.Current(light);
        Assert.True(AppTheme.MeetsAaNormalText(theme.Foreground, theme.Background));
        Assert.True(AppTheme.MeetsAaNormalText(theme.Foreground, theme.Surface));
        Assert.True(AppTheme.MeetsAaNormalText(theme.Muted, theme.Background));
        Assert.True(AppTheme.MeetsAaLargeText(theme.AccentText, theme.Accent));
        Assert.True(AppTheme.MeetsAaLargeText(theme.DangerText, theme.Danger));
        Assert.True(AppTheme.MeetsAaLargeText(theme.LiveText, theme.Live));
    }

    [Fact]
    public void DarkTheme_KeepsPulseCastTealIdentity()
    {
        Assert.Equal(Color.FromArgb(51, 211, 192), AppTheme.Dark.Accent);
        Assert.Equal(Color.FromArgb(17, 24, 31), AppTheme.Dark.Background);
        Assert.True(AppTheme.PreviewRowPercent > AppTheme.WorkspaceRowPercent);
        Assert.True(AppTheme.PreviewRowPercent > AppTheme.ActivityRowPercent);
        Assert.True(AppTheme.PrimaryButtonMinSize.Height >= 40);
        Assert.True(AppTheme.WorkspaceRowPercent >= 24F);
    }
}
