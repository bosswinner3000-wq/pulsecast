using System.Diagnostics;
using System.IO;
using System.Windows;
using PulseCast.App.Models;
using PulseCast.App.Services;
using PulseCast.App.Tests.Fakes;
using PulseCast.Studio.ViewModels;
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
        Rig.Until(() => vm.Summary.Contains(Path.GetFileName(file)), () => vm.Summary);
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
        Assert.Contains(ShellViewModel.SrtRequiredText, again.Status);
    });

    [Fact]
    public void Summary_ShowsTheReconnectedFileBeforeItExists() => Sta.Run(() =>
    {
        using var rig = new Rig();
        Process? first = null;
        var service = new StreamService(info =>
        {
            var process = MockHardwareHarness.CreateIdleProcess();
            if (first is null)
            {
                var target = info.ArgumentList[^1];
                File.WriteAllText(target[(target.LastIndexOf(']') + 1)..].Replace(@"\'", "'"), "video");
                first = process;
            }

            return process;
        })
        {
            FfmpegPath = Path.Combine(rig.Dir, "ffmpeg.exe"),
            TransientDisconnectOverride = _ => true,
            RepublishBackoff = TimeSpan.Zero,
            GracefulQuitDeadline = TimeSpan.FromMilliseconds(200),
            ForcedExitDeadline = TimeSpan.FromSeconds(2),
            DrainDeadline = TimeSpan.FromMilliseconds(200)
        };
        var vm = rig.Open(service: service);
        vm.Destination = OutputDestination.LocalTest;
        vm.Input = ShellViewModel.TestInput;
        vm.StreamKey = Rig.Key;
        vm.SaveCopy = true;
        vm.RecordingPath = Path.Combine(rig.Dir, "O'Brien", "show.mp4");

        Rig.Wait(vm.ToggleSessionAsync());
        Assert.True(vm.IsRunning, vm.Status);
        first!.Kill(entireProcessTree: true);
        Rig.Until(() => service.RecordingPaths.Count == 2 && service.Status == StreamStatus.Running, () => vm.Status);
        Rig.Until(() => vm.Summary.Contains(Path.GetFileName(service.RecordingPaths[1])), () => vm.Summary);
        Rig.Until(() => vm.Status.Contains("your copy continues in " + service.RecordingPaths[1]), () => vm.Status);

        service.TransientDisconnectOverride = _ => false;
        Rig.Wait(vm.ToggleSessionAsync());
        Rig.Until(() => vm.Summary == "Recording file: show.mp4 in " + Path.Combine(rig.Dir, "O'Brien"), () => vm.Summary);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SrtEncryption_SavedInThisWindow_StaysRequired(bool start)
    {
        Sta.Run(() =>
        {
            const string server = "srt://127.0.0.1:9000";
            const string encrypted = server + "?passphrase=dummy-passphrase";
            using var rig = new Rig();
            var vm = rig.OpenReady();
            void Save()
            {
                vm.OpenSettings.Execute(null);
                vm.CloseSettings.Execute(null);
            }

            vm.Destination = OutputDestination.CustomSrt;
            vm.ServerUrl = encrypted;
            vm.StreamKey = Rig.Key;
            vm.AlsoSendTo = OutputDestination.CustomSrt;
            vm.AlsoServerUrl = encrypted;
            vm.AlsoStreamKey = Rig.Key;
            if (start)
            {
                Rig.Wait(vm.ToggleSessionAsync());
                Assert.True(vm.IsRunning, vm.Status);
                Rig.Wait(vm.ToggleSessionAsync());
                Rig.Until(() => vm.IsEditing, () => vm.Status);
            }
            else Save();

            vm.Destination = OutputDestination.RecordToThisPc;
            vm.Destination = OutputDestination.CustomSrt;
            vm.AlsoServerUrl = server;
            Assert.Equal(server, vm.ServerUrl);
            Assert.True(vm.NeedsSrtPassphrase);
            Assert.True(vm.AlsoNeedsSrtPassphrase);

            Save();
            Assert.True(ConfigurationService.Load().SrtEncryptionRequired);
            Assert.True(ConfigurationService.Load().AlsoSrtEncryptionRequired);

            vm.SendWithoutEncryption.Execute(null);
            vm.SendAlsoWithoutEncryption.Execute(null);
            Assert.False(ConfigurationService.Load().SrtEncryptionRequired);
            Assert.False(ConfigurationService.Load().AlsoSrtEncryptionRequired);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SrtEncryption_SurvivesAFailedSaveOfAnotherServer(bool start) => Sta.Run(() =>
    {
        const string a = "srt://127.0.0.1:9000";
        const string b = "srt://127.0.0.1:9100";
        const string c = "srt://127.0.0.1:9200";
        const string secret = "?passphrase=dummy-passphrase";
        using var rig = new Rig();
        ConfigurationService.Save(new StreamPreferences
        {
            FirstRunCompleted = true,
            Destination = OutputDestination.CustomSrt,
            ServerUrl = a + secret,
            AlsoSendTo = OutputDestination.CustomSrt,
            AlsoServerUrl = a + secret
        });
        var vm = rig.Open();
        vm.Input = ShellViewModel.TestInput;
        vm.StreamKey = Rig.Key;
        vm.AlsoStreamKey = Rig.Key;

        void Use(string url) => vm.ServerUrl = vm.AlsoServerUrl = url;
        void Save()
        {
            if (start)
            {
                vm.StreamKey = vm.AlsoStreamKey = Rig.Key;
                Rig.Wait(vm.ToggleSessionAsync());
                Assert.True(vm.IsRunning, vm.Status);
                Rig.Wait(vm.ToggleSessionAsync());
                Rig.Until(() => vm.IsEditing, () => vm.Status);
                return;
            }

            vm.OpenSettings.Execute(null);
            vm.CloseSettings.Execute(null);
        }

        var blocker = ConfigurationService.ConfigFilePath + ".tmp";
        Directory.CreateDirectory(blocker);
        Use(b);
        Save();
        Use(c + secret);
        Save();
        Assert.Equal(a, ConfigurationService.Load().ServerUrl);
        Directory.Delete(blocker);

        foreach (var url in new[] { a, c })
        {
            Use(url);
            Assert.True(vm.NeedsSrtPassphrase, url);
            Assert.True(vm.AlsoNeedsSrtPassphrase, url);
        }

        vm.SendWithoutEncryption.Execute(null);
        Assert.False(vm.NeedsSrtPassphrase);
        Assert.False(vm.AlsoNeedsSrtPassphrase);
        Use(a);
        Assert.True(vm.NeedsSrtPassphrase);
    });

    [Fact]
    public void SrtEncryption_SharedServerInUse_ExplainsInsteadOfOfferingOptOut() => Sta.Run(() =>
    {
        const string server = "srt://127.0.0.1:9000";
        const string encrypted = server + "?passphrase=dummy-passphrase";
        using var rig = new Rig();
        var vm = rig.OpenReady();
        vm.Destination = OutputDestination.CustomSrt;
        vm.ServerUrl = encrypted;
        vm.StreamKey = Rig.Key;
        vm.AlsoSendTo = OutputDestination.CustomSrt;
        vm.AlsoServerUrl = server;
        vm.AlsoStreamKey = Rig.Key;
        vm.OpenSettings.Execute(null);
        vm.CloseSettings.Execute(null);

        Assert.Contains(PlainMessages.Describe("Also send to: " + SrtEncryption.SharedMessage), vm.Status);
        Assert.DoesNotContain("?passphrase=", vm.Status);
        Assert.True(vm.ShowsAlsoPassphraseLink);
        Assert.False(vm.AlsoNeedsSrtPassphrase);

        vm.AlsoServerUrl = encrypted;
        vm.ServerUrl = server;
        Assert.Contains(ShellViewModel.SrtSharedText, vm.Status);
        Assert.False(vm.NeedsSrtPassphrase);

        // An address left behind on an unused output does not count.
        vm.AlsoSendTo = DualOutput.Off;
        Assert.Contains(ShellViewModel.SrtRequiredText, vm.Status);
        Assert.True(vm.NeedsSrtPassphrase);
        vm.SendWithoutEncryption.Execute(null);
        Assert.False(vm.NeedsSrtPassphrase);
        Assert.False(ConfigurationService.Load().SrtEncryptionRequired);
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
            AlsoServerUrl = "srt://127.0.0.1:9100?passphrase=dummy-passphrase"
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
        Assert.Contains(PlainMessages.Describe("Also send to: " + SrtEncryption.RequiredMessage), vm.Status);
        Assert.False(ConfigurationService.Load().SrtEncryptionRequired);
        Assert.True(ConfigurationService.Load().AlsoSrtEncryptionRequired);

        Assert.False(vm.IsAdvancedOpen);
        Assert.Equal(Visibility.Visible, w.SendAlsoWithoutEncryptionShortcut.Visibility);
        Assert.Same(w.SendAlsoWithoutEncryptionButton.Command, w.SendAlsoWithoutEncryptionShortcut.Command);
        w.SendAlsoWithoutEncryptionShortcut.Command.Execute(null);
        Rig.Pump();
        Assert.Equal(Visibility.Collapsed, w.SendAlsoWithoutEncryptionButton.Visibility);
        Assert.DoesNotContain(ShellViewModel.SrtRequiredText, vm.Status);
        Assert.Equal(Visibility.Collapsed, w.SendAlsoWithoutEncryptionShortcut.Visibility);
        Assert.DoesNotContain("used encryption before", vm.Status);
        Assert.DoesNotContain(SrtEncryption.RequiredMessage, vm.Status);
        w.Close();

        var again = rig.Open();
        Assert.False(again.NeedsSrtPassphrase);
        Assert.False(again.AlsoNeedsSrtPassphrase);
    });
}
