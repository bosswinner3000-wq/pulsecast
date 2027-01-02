using System.IO;
using System.Windows;
using PulseCast.App.Models;
using PulseCast.App.Services;
using Xunit;

namespace PulseCast.Studio.Tests;

[Collection("WPF")]
public class RecordingLocationTests
{
    [Fact]
    public void Summary_ShowsTheNewFile_AndTheSettingStaysTheSame() => Sta.Run(() =>
    {
        using var rig = new Rig();
        var vm = rig.OpenReady();
        vm.SaveCopy = true;
        vm.RecordingPath = LocalRecordingPaths.DefaultRecordingPath();
        Assert.Contains("a new file each time in " + Path.GetDirectoryName(vm.RecordingPath), vm.Summary);

        var chosen = Path.Combine(rig.Dir, "show.mp4");
        File.WriteAllText(chosen, "earlier");
        vm.RecordingPath = chosen;

        var raised = false;
        vm.PropertyChanged += (_, e) => raised |= e.PropertyName == nameof(vm.Summary);
        Rig.Wait(vm.ToggleSessionAsync());
        Assert.True(vm.IsRunning, vm.Status);
        var file = Assert.Single(rig.Service.RecordingPaths);
        Assert.NotEqual(chosen, file);
        File.WriteAllText(file, "video");

        Rig.Wait(vm.ToggleSessionAsync());
        Rig.Until(() => vm.Summary.Contains(file), () => vm.Summary);
        Assert.True(raised);
        Assert.Equal("earlier", File.ReadAllText(chosen));
        Assert.Equal(chosen, vm.RecordingPath);
        Assert.Equal(chosen, ConfigurationService.Load().LocalRecordingPath);
    });

    [Fact]
    public void SrtEncryption_BlocksGoLiveAfterRestart() => Sta.Run(() =>
    {
        using var rig = new Rig();
        var vm = rig.OpenReady();
        vm.Destination = OutputDestination.CustomSrt;
        vm.ServerUrl = "srt://127.0.0.1:9000?passphrase=dummy-passphrase";
        vm.StreamKey = Rig.Key;
        vm.OpenSettings.Execute(null);
        vm.CloseSettings.Execute(null);

        var again = rig.Open();
        again.StreamKey = Rig.Key;
        Assert.Contains(SrtEncryption.RequiredMessage, again.Status);
    });

    [Fact]
    public void SendWithoutEncryption_ShowsOnlyWhileBlocked_AndIsRemembered() => Sta.Run(() =>
    {
        const string server = "srt://127.0.0.1:9000";
        const string encrypted = server + "?passphrase=dummy-passphrase";
        using var rig = new Rig();
        ConfigurationService.Save(new StreamPreferences
        {
            FirstRunCompleted = true,
            Destination = OutputDestination.CustomSrt,
            ServerUrl = encrypted,
            AlsoSendTo = OutputDestination.CustomSrt,
            AlsoServerUrl = encrypted
        });

        var vm = rig.Open();
        var w = new MainWindow(vm);
        vm.StreamKey = Rig.Key;
        vm.AlsoStreamKey = Rig.Key;
        Rig.Pump();
        Assert.Equal(Visibility.Visible, w.SendWithoutEncryptionButton.Visibility);
        Assert.Equal(Visibility.Visible, w.SendAlsoWithoutEncryptionButton.Visibility);

        vm.ServerUrl = encrypted;
        Rig.Pump();
        Assert.Equal(Visibility.Collapsed, w.SendWithoutEncryptionButton.Visibility);
        vm.ServerUrl = server;
        Rig.Pump();
        Assert.Equal(Visibility.Visible, w.SendWithoutEncryptionButton.Visibility);

        w.SendWithoutEncryptionButton.Command.Execute(null);
        Rig.Pump();
        Assert.Equal(Visibility.Collapsed, w.SendWithoutEncryptionButton.Visibility);
        Assert.Equal(Visibility.Visible, w.SendAlsoWithoutEncryptionButton.Visibility);
        Assert.Contains("Second destination: " + SrtEncryption.RequiredMessage, vm.Status);
        Assert.False(ConfigurationService.Load().SrtEncryptionRequired);
        Assert.True(ConfigurationService.Load().AlsoSrtEncryptionRequired);

        w.SendAlsoWithoutEncryptionButton.Command.Execute(null);
        Rig.Pump();
        Assert.Equal(Visibility.Collapsed, w.SendAlsoWithoutEncryptionButton.Visibility);
        Assert.DoesNotContain(SrtEncryption.RequiredMessage, vm.Status);
        w.Close();

        var again = rig.Open();
        Assert.False(again.NeedsSrtPassphrase);
        Assert.False(again.AlsoNeedsSrtPassphrase);
    });
}
