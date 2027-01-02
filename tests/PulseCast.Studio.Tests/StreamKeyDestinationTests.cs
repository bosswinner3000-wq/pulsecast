using PulseCast.App.Models;
using PulseCast.App.Services;
using PulseCast.Studio.ViewModels;
using Xunit;
using static PulseCast.Studio.Tests.Ported;

namespace PulseCast.Studio.Tests;

[Collection("WPF")]
public class StreamKeyDestinationTests
{
    private const string Key = "bound-dummy-key";
    private const string OtherKey = "bound-other-dummy-key";
    private static string Primary => StreamKeyStore.FilePath(StreamKeySlot.Primary);

    private static void SaveTwitch(bool key = false)
    {
        ConfigurationService.Save(new StreamPreferences
        {
            FirstRunCompleted = true,
            Destination = OutputDestination.Twitch,
            Platform = StreamingPlatform.Twitch,
            ServerUrl = OutputDestination.SuggestedServerUrl(OutputDestination.Twitch)!,
            SaveKeyForReuse = key
        });
        if (key) Assert.True(StreamKeyStore.TrySave(StreamKeySlot.Primary, Key, out _));
    }

    private static void SaveSettings(ShellViewModel vm)
    {
        vm.OpenSettings.Execute(null);
        vm.CloseSettings.Execute(null);
    }

    [Fact]
    public void SwitchingDestination_ClearsTheFieldAndBox_AndKeepsCiphertext() => Run(rig =>
    {
        SaveTwitch(key: true);
        var before = File.ReadAllBytes(Primary);
        var vm = rig.Open(developer: false);
        var w = new MainWindow(vm);
        Layout(w);
        Assert.Equal(Key, w.KeyBox.Password);

        w.DestinationBox.SelectedItem = OutputDestination.YouTube;
        Rig.Pump();
        Assert.Equal(string.Empty, vm.StreamKey);
        Assert.Equal(string.Empty, w.KeyBox.Password);
        Assert.Equal(before, File.ReadAllBytes(Primary));

        w.DestinationBox.SelectedItem = OutputDestination.Twitch;
        Rig.Pump();
        Assert.Equal(Key, vm.StreamKey);
        Assert.Equal(Key, w.KeyBox.Password);
        Assert.Equal(before, File.ReadAllBytes(Primary));
        w.Close();
    });

    [Fact]
    public void ChangingTheServer_ClearsTheKey_ButTheSameServerKeepsIt() => Run(rig =>
    {
        var vm = rig.Open(developer: false);
        vm.Destination = OutputDestination.CustomRtmp;
        vm.ServerUrl = "rtmps://one.example.com/live";
        vm.StreamKey = Key;
        vm.ServerUrl = "rtmps://one.example.com/live2";
        Assert.Equal(Key, vm.StreamKey);
        vm.ServerUrl = "rtmps://two.example.com/live";
        Assert.Equal(string.Empty, vm.StreamKey);
        vm.ServerUrl = "rtmps://one.example.com/live";
        Assert.Equal(Key, vm.StreamKey);
    });

    [Fact]
    public void KeyTypedBeforeTheAddress_StaysWithThatAddress() => Run(rig =>
    {
        var vm = rig.Open(developer: false);
        vm.Destination = OutputDestination.CustomRtmp;
        vm.StreamKey = Key;
        vm.RememberKey = true;
        vm.ServerUrl = "rtmps://o";
        vm.ServerUrl = "rtmps://one.example.com/live";
        Assert.Equal(Key, vm.StreamKey);
        var again = rig.Open(developer: false);
        Assert.Equal("rtmps://one.example.com/live", again.ServerUrl);
        Assert.Equal(Key, again.StreamKey);
    });

    [Fact]
    public void SecondDestination_KeepsItsOwnKey() => Run(rig =>
    {
        var vm = rig.Open();
        var w = new MainWindow(vm);
        vm.AlsoSendTo = OutputDestination.YouTube;
        w.AlsoKeyBox.Password = Key;
        vm.RememberAlsoKey = true;
        vm.AlsoSendTo = DualOutput.Off;
        vm.AlsoSendTo = OutputDestination.Twitch;
        Rig.Pump();
        Assert.Equal(string.Empty, vm.AlsoStreamKey);
        Assert.Equal(string.Empty, w.AlsoKeyBox.Password);
        Assert.Equal(Key, StreamKeyStore.TryLoad(StreamKeySlot.Also).Key);
        vm.AlsoSendTo = OutputDestination.YouTube;
        Rig.Pump();
        Assert.Equal(Key, w.AlsoKeyBox.Password);
        w.Close();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SavedKey_StaysWithItsDestination_AfterSettingsMoveOn(bool legacy) => Run(rig =>
    {
        SaveTwitch(key: legacy);
        var vm = rig.Open(developer: false);
        if (!legacy)
        {
            vm.StreamKey = Key;
            vm.RememberKey = true;
        }

        var before = File.ReadAllBytes(Primary);
        vm.Destination = OutputDestination.YouTube;
        SaveSettings(vm);
        Assert.Equal(OutputDestination.YouTube, ConfigurationService.Load().Destination);

        var again = rig.Open(developer: false);
        Assert.Equal(string.Empty, again.StreamKey);
        Assert.Contains("Twitch", again.Status);
        Assert.Equal(before, File.ReadAllBytes(Primary));
        again.Destination = OutputDestination.Twitch;
        Assert.Equal(Key, again.StreamKey);
    });

    [Fact]
    public void StartingAnotherDestination_KeepsTheSetAsideKey() => Run(rig =>
    {
        SaveTwitch(key: true);
        var vm = rig.Open();
        vm.Input = ShellViewModel.TestInput;
        vm.Destination = OutputDestination.CustomWhip;
        Assert.Equal(string.Empty, vm.StreamKey);
        Rig.Wait(vm.ToggleSessionAsync());
        Assert.Equal(OutputDestination.CustomWhip, ConfigurationService.Load().Destination);
        Assert.Equal(Key, StreamKeyStore.TryLoad(StreamKeySlot.Primary).Key);
    });

    [Fact]
    public void Guide_ChoosingAnotherDestination_DoesNotCarryTheKey() => Run(rig =>
    {
        SaveTwitch(key: true);
        var vm = rig.Open(developer: false);
        vm.OpenSetupGuide.Execute(null);
        vm.Guide.Destination = OutputDestination.YouTube;
        for (var i = 0; i < 3; i++) vm.Guide.Next.Execute(null);
        Assert.Equal(string.Empty, vm.StreamKey);
        var again = rig.Open(developer: false);
        Assert.Equal(OutputDestination.YouTube, again.Destination);
        Assert.Equal(string.Empty, again.StreamKey);
        Assert.Equal(Key, StreamKeyStore.TryLoad(StreamKeySlot.Primary).Key);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RememberedKey_SavesItsDestination(bool reuseAlreadyOn) => Run(rig =>
    {
        SaveTwitch(key: reuseAlreadyOn);
        var vm = rig.Open(developer: false);
        vm.Destination = OutputDestination.YouTube;
        vm.StreamKey = OtherKey;
        vm.RememberKey = true;
        vm.AlsoSendTo = OutputDestination.Twitch;
        vm.AlsoStreamKey = Key;
        vm.RememberAlsoKey = true;

        var again = rig.Open(developer: false);
        Assert.Equal(OutputDestination.YouTube, again.Destination);
        Assert.Equal(OtherKey, again.StreamKey);
        Assert.Equal(OutputDestination.Twitch, again.AlsoSendTo);
        Assert.Equal(Key, again.AlsoStreamKey);
    });

    [Fact]
    public void FreshInstall_RemembersTheShownDestination() => Run(rig =>
    {
        var vm = rig.Open(developer: false);
        vm.StreamKey = Key;
        vm.RememberKey = true;
        var again = rig.Open(developer: false);
        Assert.Equal(OutputDestination.Twitch, again.Destination);
        Assert.Equal(Key, again.StreamKey);
    });

    [Fact]
    public void UnreadableSettings_RestoreABoundKeyWithItsDestination() => Run(rig =>
    {
        var vm = rig.Open(developer: false);
        vm.Destination = OutputDestination.YouTube;
        vm.StreamKey = Key;
        vm.RememberKey = true;
        File.WriteAllText(ConfigurationService.ConfigFilePath, "{ broken");
        var again = rig.Open(developer: false);
        Assert.Equal(OutputDestination.YouTube, again.Destination);
        Assert.Equal(Key, again.StreamKey);
        again.StreamKey = OtherKey;
        Assert.Equal("{ broken", File.ReadAllText(ConfigurationService.ConfigFilePath));
        Assert.Equal(OtherKey, StreamKeyStore.TryLoad(StreamKeySlot.Primary).Key);
    });

    [Theory]
    [InlineData(OutputDestination.CustomSrt)]
    [InlineData(OutputDestination.CustomWhip)]
    public void SrtAndWhip_StartEmptyOutsideDeveloperOptions(string destination) => Run(rig =>
    {
        var vm = rig.Open(developer: false);
        vm.Destination = destination;
        vm.AlsoSendTo = destination;
        Assert.Equal(string.Empty, vm.ServerUrl);
        Assert.Equal(string.Empty, vm.AlsoServerUrl);
        SaveSettings(vm);
        var again = rig.Open(developer: false);
        Assert.Equal(string.Empty, again.ServerUrl);
        Assert.Equal(string.Empty, again.AlsoServerUrl);

        var dev = rig.Open();
        dev.Destination = OutputDestination.Twitch;
        dev.Destination = destination;
        Assert.Equal(OutputDestination.SuggestedServerUrl(destination), dev.ServerUrl);
    });
}
