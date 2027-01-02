using System.IO;
using System.Windows;
using System.Windows.Automation;
using PulseCast.App.Models;
using PulseCast.App.Services;
using PulseCast.Studio.ViewModels;
using Xunit;
using static PulseCast.Studio.Tests.Ported;

namespace PulseCast.Studio.Tests;

[Collection("WPF")]
public class SrtKeyBindingTests
{
    private const string A = "srt://127.0.0.1:9000";
    private const string B = "srt://127.0.0.1:9100";
    private const string Secret = "?passphrase=dummy-passphrase";

    private static void Save(string main, string also, bool remember = false) => ConfigurationService.Save(new StreamPreferences
    {
        FirstRunCompleted = true,
        Destination = OutputDestination.CustomSrt,
        ServerUrl = main,
        AlsoSendTo = OutputDestination.CustomSrt,
        AlsoServerUrl = also,
        SaveKeyForReuse = remember
    });

    private static (string Url, bool Required) Stored(bool also)
    {
        var prefs = ConfigurationService.Load();
        Assert.DoesNotContain("dummy-passphrase", File.ReadAllText(ConfigurationService.ConfigFilePath));
        return also ? (prefs.AlsoServerUrl, prefs.AlsoSrtEncryptionRequired) : (prefs.ServerUrl, prefs.SrtEncryptionRequired);
    }

    private static void Use(ShellViewModel vm, bool also, string url)
    {
        if (also) vm.AlsoServerUrl = url; else vm.ServerUrl = url;
    }

    private static void Remember(ShellViewModel vm, bool also)
    {
        if (also) { vm.AlsoStreamKey = Rig.Key; vm.RememberAlsoKey = true; }
        else { vm.StreamKey = Rig.Key; vm.RememberKey = true; }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SavingAKey_DoesNotCarryTheRequirementToAnotherServer(bool also) => Run(rig =>
    {
        Save(also ? "srt://127.0.0.1:9200" : A + Secret, also ? A + Secret : "srt://127.0.0.1:9200");
        var vm = rig.Open();
        Use(vm, also, B);
        Remember(vm, also);
        Assert.Equal((B, false), Stored(also));
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SavingAKey_KeepsTheRequirementOfTheNewServer(bool also) => Run(rig =>
    {
        Save(also ? A + Secret : B, also ? B : A + Secret);
        var vm = rig.Open();
        Use(vm, also, A);
        Remember(vm, also);
        Assert.Equal((A, true), Stored(also));

        const string typed = "srt://127.0.0.1:9300";
        Use(vm, also, typed + Secret);
        if (also) vm.AlsoStreamKey = "another-dummy-key"; else vm.StreamKey = "another-dummy-key";
        Assert.Equal((typed, true), Stored(also));
    });

    [Fact]
    public void HeldDestination_KeepsItsOwnRequirement() => Run(rig =>
    {
        Save(A + Secret, "srt://127.0.0.1:9200", remember: true);
        Assert.True(StreamKeyStore.TrySave(StreamKeySlot.Primary, Rig.Key, out _));
        var vm = rig.Open();
        Assert.Equal(Rig.Key, vm.StreamKey);
        var blocker = Path.Combine(Path.GetDirectoryName(StreamKeyStore.FilePath(StreamKeySlot.Primary))!,
            StreamKeyBinding.FileName(StreamKeySlot.Primary) + ".tmp");
        Directory.CreateDirectory(blocker);
        vm.ServerUrl = B;
        vm.OpenSettings.Execute(null);
        vm.CloseSettings.Execute(null);
        Assert.Equal((A, true), Stored(false));

        vm.Input = ShellViewModel.TestInput;
        vm.StreamKey = "another-dummy-key";
        vm.AlsoStreamKey = Rig.Key;
        Rig.Wait(vm.ToggleSessionAsync());
        Assert.True(vm.IsRunning, vm.Status);
        Assert.Equal((A, true), Stored(false));
        Rig.Wait(vm.ToggleSessionAsync());
        Directory.Delete(blocker);
    });

    [Fact]
    public void MainPanelShortcut_MatchesTheOtherButtons_AndOffersUndo() => Run(rig =>
    {
        Save(A, B + Secret);
        var vm = rig.Open();
        vm.Input = ShellViewModel.TestInput;
        vm.StreamKey = Rig.Key;
        vm.AlsoStreamKey = Rig.Key;
        Assert.Contains("Stop requiring encryption", vm.Status);
        Assert.DoesNotContain("?passphrase=", vm.Status);
        var w = new MainWindow(vm);
        Layout(w);
        Assert.StartsWith("Stop requiring encryption", AutomationProperties.GetName(w.SendAlsoWithoutEncryptionShortcut));
        Assert.True(Bounds(w, w.DestinationPanel).Contains(Bounds(w, w.SendAlsoWithoutEncryptionShortcut)));
        Assert.True(Bounds(w, w.DestinationPanel).Contains(Bounds(w, w.GoLiveButton)));

        w.SendAlsoWithoutEncryptionShortcut.Command.Execute(null);
        Layout(w);
        Assert.True(vm.ShowsAlsoSrtUndoShortcut);
        Assert.True(Bounds(w, w.UndoAlsoSrtDropShortcut).Height > 0);
        w.UndoAlsoSrtDropShortcut.Command.Execute(null);
        Layout(w);
        Assert.True(vm.AlsoNeedsSrtPassphrase);
        Assert.Equal(Visibility.Visible, w.SendAlsoWithoutEncryptionShortcut.Visibility);

        // A server shared by both outputs gets one Undo on the main panel.
        vm.ServerUrl = B;
        vm.SendWithoutEncryption.Execute(null);
        Assert.True(vm.CanUndoSrtDrop && vm.CanUndoAlsoSrtDrop);
        Assert.False(vm.ShowsAlsoSrtUndoShortcut);
        Close(vm, w);
    });
}
