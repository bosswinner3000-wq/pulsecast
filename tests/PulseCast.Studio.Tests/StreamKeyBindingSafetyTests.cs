using System.Windows;
using System.Windows.Controls;
using PulseCast.App.Models;
using PulseCast.App.Services;
using PulseCast.Studio.ViewModels;
using Xunit;
using static PulseCast.Studio.Tests.Ported;

namespace PulseCast.Studio.Tests;

[Collection("WPF")]
public class StreamKeyBindingSafetyTests
{
    private const string Key = "safety-dummy-key";
    private const string A = "rtmps://one.example.com/live";
    private const string B = "rtmps://two.example.com/live";
    private const StreamKeySlot Primary = StreamKeySlot.Primary;
    private static string Blob => StreamKeyStore.FilePath(Primary);
    private static string Binding => Path.Combine(StreamKeyStore.StorageDirectory, StreamKeyBinding.FileName(Primary));

    private static FileStream Lock(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.None);

    private static void LegacyTwitch()
    {
        ConfigurationService.Save(new StreamPreferences
        {
            FirstRunCompleted = true,
            Destination = OutputDestination.Twitch,
            Platform = StreamingPlatform.Twitch,
            ServerUrl = OutputDestination.SuggestedServerUrl(OutputDestination.Twitch)!,
            SaveKeyForReuse = true
        });
        Assert.True(StreamKeyStore.TrySave(Primary, Key, out _));
    }

    private static void SaveSettings(ShellViewModel vm)
    {
        vm.OpenSettings.Execute(null);
        vm.CloseSettings.Execute(null);
    }

    private static ShellViewModel KeyBeforeAddress(Rig rig)
    {
        var vm = rig.Open(developer: false);
        vm.Destination = OutputDestination.CustomRtmp;
        vm.StreamKey = Key;
        vm.RememberKey = true;
        return vm;
    }

    private static void BoundThenMoved(Rig rig)
    {
        var vm = rig.Open(developer: false);
        vm.StreamKey = Key;
        vm.RememberKey = true;
        vm.Destination = OutputDestination.YouTube;
        SaveSettings(vm);
    }

    [Fact]
    public void TurningReuseOff_WorksWhenTheBindingCannotBeWritten() => Run(rig =>
    {
        LegacyTwitch();
        var vm = rig.Open(developer: false);
        Directory.CreateDirectory(Binding + ".tmp");
        vm.RememberKey = false;
        Assert.False(vm.RememberKey);
        Assert.False(File.Exists(Blob));
        Assert.False(ConfigurationService.Load().SaveKeyForReuse);
    });

    [Fact]
    public void SafeMode_KeepsTheSecondOutputOff() => Run(rig =>
    {
        var vm = rig.Open(developer: false);
        vm.AlsoSendTo = OutputDestination.YouTube;
        vm.AlsoStreamKey = Key;
        vm.RememberAlsoKey = true;
        File.WriteAllText(ConfigurationService.ConfigFilePath, "{ broken");
        SafeMode.IsActive = true;
        try
        {
            var safe = rig.Open(developer: false);
            Assert.Equal(DualOutput.Off, safe.AlsoSendTo);
            safe.AlsoSendTo = OutputDestination.Twitch;
            Assert.Equal(string.Empty, safe.AlsoStreamKey);
            Assert.True(StreamKeyStore.MayExist(StreamKeySlot.Also));
        }
        finally { SafeMode.IsActive = false; }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LockedLegacyKey_KeepsItsDestination_WithoutBlockingOtherSettings(bool lockedAtLaunch) => Run(rig =>
    {
        LegacyTwitch();
        var vm = lockedAtLaunch ? null : rig.Open(developer: false);
        using (Lock(Blob))
        {
            vm ??= rig.Open(developer: false);
            vm.Destination = OutputDestination.YouTube;
            vm.BitrateText = "2500";
            SaveSettings(vm);
        }

        var saved = ConfigurationService.Load();
        Assert.Equal(2500, saved.BitrateKbps);
        Assert.Equal(OutputDestination.Twitch, saved.Destination);
        Assert.Equal(Key, rig.Open(developer: false).StreamKey);

        SaveSettings(vm!);
        Assert.Equal(OutputDestination.YouTube, ConfigurationService.Load().Destination);
        Assert.Equal(string.Empty, rig.Open(developer: false).StreamKey);
    });

    [Fact]
    public void LockedLegacyKey_KeepsItsDestinationThroughAStart() => Run(rig =>
    {
        LegacyTwitch();
        var vm = rig.Open();
        vm.Input = ShellViewModel.TestInput;
        vm.Destination = OutputDestination.CustomWhip;
        using (Lock(Blob)) Rig.Wait(vm.ToggleSessionAsync());
        Assert.Equal(OutputDestination.Twitch, ConfigurationService.Load().Destination);
        Assert.Equal(Key, StreamKeyStore.TryLoad(Primary).Key);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FailedBindingUpdate_IsRetried(bool retryByTyping) => Run(rig =>
    {
        var vm = KeyBeforeAddress(rig);
        Directory.CreateDirectory(Binding + ".tmp");
        vm.ServerUrl = "rtmps://o";
        Assert.Contains("Could not save", vm.Status);
        Directory.Delete(Binding + ".tmp");
        if (retryByTyping) vm.ServerUrl = A;
        else SaveSettings(vm);
        var again = rig.Open(developer: false);
        Assert.Equal(vm.ServerUrl, again.ServerUrl);
        Assert.Equal(Key, again.StreamKey);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UnreadableBinding_KeepsTheKeyAside(bool locked) => Run(rig =>
    {
        BoundThenMoved(rig);
        if (!locked) File.WriteAllText(Binding, "garbage");
        using (locked ? Lock(Binding) : null)
        {
            var vm = rig.Open(developer: false);
            Assert.Equal(string.Empty, vm.StreamKey);
            Assert.Contains("saved stream key", vm.Status);
            SaveSettings(vm);
        }

        Assert.Equal(Key, StreamKeyStore.TryLoad(Primary).Key);
        Assert.Equal(string.Empty, rig.Open(developer: false).StreamKey);
    });

    [Fact]
    public void FailedSaveOverALockedKey_KeepsItsBinding() => Run(rig =>
    {
        BoundThenMoved(rig);
        var vm = rig.Open(developer: false);
        using (Lock(Blob)) vm.StreamKey = "other-dummy-key";
        Assert.Equal(OutputDestination.Twitch, StreamKeyBinding.Read(Primary)?.Destination);
        Assert.Equal(string.Empty, rig.Open(developer: false).StreamKey);
    });

    [Fact]
    public void KeySavedWithoutAnAddress_FollowsTheFirstAddressLater() => Run(rig =>
    {
        var vm = KeyBeforeAddress(rig);
        vm.Destination = OutputDestination.Twitch;
        vm.Destination = OutputDestination.CustomRtmp;
        Assert.Equal(Key, vm.StreamKey);
        var again = rig.Open(developer: false);
        Assert.Equal(Key, again.StreamKey);
        vm.ServerUrl = A;
        Assert.Equal(Key, vm.StreamKey);
        again.ServerUrl = A;
        Assert.Equal(Key, again.StreamKey);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LeavingTheAddressField_FixesTheKeysServer(bool also) => Run(rig =>
    {
        var vm = rig.Open(developer: false);
        var w = new MainWindow(vm);
        vm.IsAdvancedOpen = true;
        vm.Destination = OutputDestination.CustomRtmp;
        vm.AlsoSendTo = OutputDestination.CustomRtmp;
        Layout(w);
        var box = also ? w.AlsoDetails.Children.OfType<TextBox>().Single() : w.ServerUrlBox;
        (also ? w.AlsoKeyBox : w.KeyBox).Password = Key;
        box.Text = "rtmps://o";
        box.Text = A;
        Assert.Equal(Key, also ? vm.AlsoStreamKey : vm.StreamKey);
        box.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent, box));
        box.Text = B;
        Assert.Equal(string.Empty, also ? vm.AlsoStreamKey : vm.StreamKey);
        w.Close();
    });
}
