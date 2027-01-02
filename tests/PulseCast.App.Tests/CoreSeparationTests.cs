using System.Security.Cryptography;
using System.Text;
using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

public class CoreSeparationTests
{
    [Fact]
    public void CoreAssembly_HasNoUiDependency()
    {
        var core = typeof(StreamService).Assembly;
        Assert.Equal("PulseCast.Core", core.GetName().Name);

        var references = core.GetReferencedAssemblies().Select(a => a.Name ?? "").ToArray();
        Assert.Contains("System.Drawing.Common", references);
        Assert.DoesNotContain(references, name =>
            name.StartsWith("System.Windows.Forms", StringComparison.Ordinal)
            || name is "PulseCast.App" or "PulseCast.Studio" or "PresentationCore" or "PresentationFramework" or "WindowsBase");
    }

    [Fact]
    public void HotkeyKey_KeepsEverySavedKeyNameAndValue()
    {
        // Saved shortcuts use the WinForms key names. This digest was taken from System.Windows.Forms.Keys.
        var names = Enum.GetNames<HotkeyKey>().Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(194, names.Length);
        var table = string.Join(',', names.Select(n => $"{n}={(int)Enum.Parse<HotkeyKey>(n)}"));
        Assert.Equal("1C82AF9A4CA0C94E0AC0DD526844016D83ECBF53D8A97FCAF66764B2719A3DF7",
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(table))));
    }

    [Fact]
    public void BoundedDispatcher_ImplementsCoreInterface() =>
        Assert.True(typeof(IUiThreadDispatcher).IsAssignableFrom(typeof(BoundedUiDispatcher)));
}
