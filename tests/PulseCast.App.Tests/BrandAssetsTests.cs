using System.Drawing;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using PulseCast.App.Branding;
using PulseCast.App.Capture.Phone;
using PulseCast.App.UI;
using Xunit;

namespace PulseCast.App.Tests;

[Collection("PulseCastConfigFile")]
public class BrandAssetsTests
{
    [Fact]
    public void Icon_HoldsSmallAndLargeFrames()
    {
        var ico = BrandAssets.Read(BrandAssets.Icon);
        var count = BitConverter.ToUInt16(ico, 4);
        var sizes = Enumerable.Range(0, count).Select(i => ico[6 + 16 * i] == 0 ? 256 : ico[6 + 16 * i]).ToArray();
        Assert.Superset(new HashSet<int> { 16, 32, 48, 256 }, sizes.ToHashSet());
        using var stream = new MemoryStream(ico);
        using var icon = new Icon(stream, 32, 32);
        Assert.Equal(32, icon.Width);
    }

    [Fact]
    public void LogoTile_StandsOutOnBothThemes()
    {
        using var stream = new MemoryStream(BrandAssets.Read(BrandAssets.MarkPng));
        using var mark = new Bitmap(stream);
        var rim = mark.GetPixel(64, 4);
        var tile = mark.GetPixel(64, 112);
        Assert.True(AppTheme.MeetsNonTextContrast(rim, AppTheme.Dark.Background));
        Assert.True(AppTheme.MeetsNonTextContrast(tile, AppTheme.Light.Background));
        Assert.True(AppTheme.MeetsNonTextContrast(Color.White, tile));
    }

    [Fact]
    public void WebPages_CarryLogoAndFavicon()
    {
        foreach (var html in new[]
        {
            RemoteControlPage.RenderHtml(new RemoteControlPageModel("AB12CD", ["Screen"])),
            PhoneWebAppPage.RenderHtml(new PhoneWebAppPageModel("AB12CD", ["720p"]))
        })
        {
            Assert.Single(Regex.Matches(html, "rel=\"icon\""));
            Assert.Contains("href=\"data:image/png;base64,", html);
            Assert.Contains("<h1><svg", html);
            Assert.Single(Regex.Matches(html, "<title>"));
        }
    }

    [Fact]
    public void BrandPage_ReplacesEmptyFavicon()
    {
        var html = BrandAssets.BrandPage("<head><link rel=\"icon\" href=\"data:,\" /></head><h1>PulseCast</h1>");
        Assert.Single(Regex.Matches(html, "rel=\"icon\""));
    }

    [Fact]
    public void AppSource_HasNoEarlyBuildWording()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "global.json"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var sep = Path.DirectorySeparatorChar;
        var files = Directory.EnumerateFiles(Path.Combine(dir.FullName, "src"), "*.*", SearchOption.AllDirectories)
            .Where(f => (f.EndsWith(".cs") || f.EndsWith(".xaml")) && !f.Contains($"{sep}obj{sep}") && !f.Contains($"{sep}bin{sep}"));
        Assert.All(files, f => Assert.False(Regex.IsMatch(File.ReadAllText(f), @"early[\s-]+build", RegexOptions.IgnoreCase), f));
    }

    [Fact]
    public void WinFormsWindows_ShowLogoAndIcon()
    {
        Exception? fault = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var form = new MainForm { SuppressFirstRunGuide = true };
                Assert.Same(BrandLogo.WindowIcon, form.Icon);
                Assert.IsType<BrandLogoBox>(form.Controls.Find("brandLogo", true).Single());

                using var guide = new FirstRunGuideForm();
                Assert.Same(BrandLogo.WindowIcon, guide.Icon);
                var logo = guide.Controls.Find("guideLogo", true).Single();
                Assert.DoesNotContain(guide.Controls.OfType<Label>(), l => l.Bounds.IntersectsWith(logo.Bounds));
            }
            catch (Exception ex) { fault = ex; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(25)));
        if (fault is not null) throw fault;
    }
}
