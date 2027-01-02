using System.Windows.Forms;
using PulseCast.App.Services;
using PulseCast.App.UI;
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
            || name is "PulseCast.App" or "PresentationCore" or "PresentationFramework" or "WindowsBase");
    }

    [Fact]
    public void HotkeyKey_MatchesEveryWinFormsKeyNameAndValue()
    {
        foreach (var name in Enum.GetNames<Keys>())
        {
            Assert.True(Enum.TryParse<HotkeyKey>(name, out var key), name);
            Assert.Equal((int)Enum.Parse<Keys>(name), (int)key);
        }

        Assert.Equal(Enum.GetNames<Keys>().Length, Enum.GetNames<HotkeyKey>().Length);
    }

    [Fact]
    public void WinFormsDispatcher_ImplementsCoreInterface()
    {
        using var owner = new Control();
        IUiThreadDispatcher dispatcher = new UiThreadDispatcher(owner);
        Assert.Equal(42, dispatcher.Invoke(() => 42));
        dispatcher.Detach();
        Assert.Throws<RemoteControlUnavailableException>(() => dispatcher.Invoke(() => 42));
    }
}
