using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using PulseCast.App.Capture;
using PulseCast.App.Services;
using PulseCast.App.Tests.Fakes;
using PulseCast.Studio.ViewModels;
using Xunit;
using static PulseCast.Studio.Tests.Ported;

namespace PulseCast.Studio.Tests;

[Collection("WPF")]
public class UxDesktopFixTests
{
    private static readonly AudioEndpointChoice Usb = new("usb-mic", "USB microphone");

    private static ComboBox Picker(MainWindow w) =>
        Descendants(w.Mixer).OfType<ComboBox>().Single(c => AutomationProperties.GetName(c) == "Microphone" && Visible(c));

    private static TextBlock? Shown(MainWindow w, DependencyObject root, string text)
    {
        Layout(w);
        return Descendants(root).OfType<TextBlock>().FirstOrDefault(t => t.Text.Contains(text) && Visible(t));
    }

    private static bool Visible(DependencyObject e)
    {
        for (var node = e; node is not null; node = System.Windows.Media.VisualTreeHelper.GetParent(node))
            if (node is UIElement { Visibility: not Visibility.Visible }) return false;
        return true;
    }

    private static void Click(MainWindow w, DependencyObject root, string label)
    {
        Layout(w);
        var button = Descendants(root).OfType<Button>().Single(b => Equals(b.Content, label) && Visible(b));
        button.Command.Execute(null);
        Rig.Pump();
    }

    private static void Save(ShellViewModel vm)
    {
        vm.OpenSettings.Execute(null);
        vm.CloseSettings.Execute(null);
    }

    // U11

    [Theory]
    [InlineData("close")]
    [InlineData("settings")]
    [InlineData("start")]
    [InlineData("guide")]
    public void SoundChoices_ComeBackNextLaunch(string how) => Run(rig =>
    {
        var vm = rig.OpenReady();
        vm.ListMicrophones([AudioEndpointChoices.DefaultMicrophone, Usb]);
        vm.Microphone = Usb;
        vm.Sound.Channels[0].Volume = 40;
        vm.Sound.Channels[0].IsMuted = true;
        vm.Sound.Channels[1].Volume = 65;
        vm.Sound.Channels[1].IsMuted = true;
        switch (how)
        {
            case "settings": Save(vm); break;
            case "start": Rig.Wait(vm.ToggleSessionAsync()); break;
            case "guide":
                vm.OpenSetupGuide.Execute(null);
                for (var i = 0; i < 3; i++) vm.Guide.Next.Execute(null);
                break;
            default: Rig.Wait(vm.ShutdownAsync()); break;
        }

        // Other save paths keep them too.
        PreferencesSession.CompleteFirstRun();
        var again = rig.Open();
        again.RememberKey = true;
        again = rig.Open();
        Assert.Equal("usb-mic", again.Microphone.Id);
        Assert.Equal(0.4f, rig.Service.Mixer.Microphone.Level, 2);
        Assert.True(rig.Service.Mixer.Microphone.IsMuted);
        Assert.Equal(0.65f, rig.Service.Mixer.Desktop.Level, 2);
        Assert.True(again.Sound.Channels[1].IsMuted);
    });

    [Fact]
    public void SoundChoices_LeaveUnreadableAndSafeModeSettingsAlone() => Run(rig =>
    {
        File.WriteAllText(ConfigurationService.ConfigFilePath, "{ broken");
        var vm = rig.Open();
        vm.Sound.Channels[0].IsMuted = true;
        Rig.Wait(vm.ShutdownAsync());
        Assert.Equal("{ broken", File.ReadAllText(ConfigurationService.ConfigFilePath));

        File.Delete(ConfigurationService.ConfigFilePath);
        SafeMode.IsActive = true;
        try
        {
            vm = rig.Open();
            vm.Sound.Channels[0].IsMuted = true;
            Rig.Wait(vm.ShutdownAsync());
            Assert.False(File.Exists(ConfigurationService.ConfigFilePath));
        }
        finally { SafeMode.IsActive = false; }
    });

    [Fact]
    public void SoundPanel_HasThePickerAndExplainsIdleMeters() => Run(rig =>
    {
        var vm = rig.OpenReady();
        var w = new MainWindow(vm);
        vm.IsAdvancedOpen = true;
        Assert.NotNull(Shown(w, w.Mixer, "Levels appear once you start."));
        var picker = Picker(w);
        Assert.Equal(vm.Microphone, picker.SelectedItem);
        Assert.DoesNotContain(Descendants(w.SettingsOverlay).OfType<ComboBox>(), c => AutomationProperties.GetName(c) == "Microphone");

        Rig.Wait(vm.ToggleSessionAsync());
        Assert.Null(Shown(w, w.Mixer, "Levels appear once you start."));
        Assert.False(picker.IsEnabled);
        w.Close();
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MissingMicrophoneNotice_StaysUntilDismissedOrEnded(bool dismiss) => Run(rig =>
    {
        rig.NextPick = new PickedSource(
            new(CaptureSelectionOutcome.Selected, "Fake display", "test", null),
            new CaptureSourceChoice(64, 36, (_, mixer) => CaptureSessionFactory.Create(
                new FakeVideoCaptureSource(64, 36, 10, 20, 30), null, null, mixer)));
        var vm = rig.Open(capture: true);
        var w = new MainWindow(vm);
        vm.StreamKey = Rig.Key;
        Rig.Wait(vm.PickScreenAsync());
        Rig.Until(() => rig.Service.IsPreviewing);
        Rig.Wait(vm.ToggleSessionAsync());
        Rig.Until(() => vm.Status.Contains("You are live"), () => vm.Status);

        ((ISessionCommandView)vm).SyncMute();
        Assert.DoesNotContain("No microphone", vm.Status);
        Assert.NotNull(Shown(w, w.Mixer, "No microphone"));
        if (dismiss)
        {
            Click(w, w.Mixer, "Dismiss");
            Assert.Null(Shown(w, w.Mixer, "No microphone"));
        }

        Rig.Wait(vm.ToggleSessionAsync());
        Rig.Until(() => vm.IsEditing);
        Assert.Null(Shown(w, w.Mixer, "No microphone"));
        w.Close();
    });

    [Fact]
    public void SavedMicrophone_SurvivesDiscoveryEvenWhenMissing() => Run(rig =>
    {
        var vm = rig.Open();
        vm.Microphone = Usb;
        Rig.Wait(vm.ShutdownAsync());

        vm = rig.Open();
        var w = new MainWindow(vm);
        Layout(w);
        vm.ListMicrophones([AudioEndpointChoices.DefaultMicrophone, Usb]);
        Layout(w);
        Assert.Equal(Usb, Picker(w).SelectedItem);
        Assert.False(vm.Sound.HasNotice);
        Rig.Wait(vm.ShutdownAsync());

        vm = rig.Open();
        w = new MainWindow(vm);
        Layout(w);
        vm.ListMicrophones([AudioEndpointChoices.DefaultMicrophone]);
        Layout(w);
        Assert.Equal("usb-mic", ((AudioEndpointChoice)Picker(w).SelectedItem).Id);
        Assert.Equal(ShellViewModel.SavedMicrophoneMissing, vm.Sound.Notice);
        Picker(w).SelectedIndex = 0;
        Assert.False(vm.Sound.HasNotice);
        Close(vm, w);
        Assert.Null(ConfigurationService.Load().Sound);
    });

    // U12

    [Fact]
    public void InvalidBitrate_KeepsSettingsOpenWithOneMessage() => Run(rig =>
    {
        var vm = rig.OpenReady();
        var w = new MainWindow(vm);
        var before = vm.BitrateText;
        vm.OpenSettings.Execute(null);
        vm.IsAdvancedOpen = true;
        vm.BitrateText = "100";
        Assert.NotNull(Shown(w, w.SettingsOverlay, "Bitrate must be between"));
        vm.CloseSettings.Execute(null);
        Assert.True(vm.IsSettingsOpen);
        Assert.Single(vm.Status.Split("Bitrate must be")[1..]);

        Click(w, w.SettingsOverlay, "Undo invalid bitrate");
        Assert.False(vm.IsSettingsOpen);
        Assert.Equal(before, vm.BitrateText);
        Assert.DoesNotContain("not saved", vm.Status);
        w.Close();
    });

    [Fact]
    public void Settings_ExplainLockedFieldsWhileLive() => Run(rig =>
    {
        var vm = rig.OpenReady();
        var w = new MainWindow(vm);
        vm.IsAdvancedOpen = true;
        vm.SaveCopy = true;
        vm.OpenSettings.Execute(null);
        vm.RecordingPath = "clip.txt";
        Assert.NotNull(Shown(w, w.SettingsOverlay, "must end in .mp4"));
        Assert.Null(Shown(w, w.SettingsOverlay, "Stop streaming to change these settings."));
        vm.SaveCopy = false;
        vm.CloseSettings.Execute(null);

        Rig.Wait(vm.ToggleSessionAsync());
        vm.OpenSettings.Execute(null);
        Assert.NotNull(Shown(w, w.SettingsOverlay, "Stop streaming to change these settings."));
        w.Close();
    });

    // U13

    [Fact]
    public void ClearedKey_LeavesALastingNote() => Run(rig =>
    {
        var vm = rig.Open(developer: false);
        var w = new MainWindow(vm);
        vm.Destination = OutputDestination.CustomRtmp;
        vm.ServerUrl = "rtmp://example.test/live";
        vm.StreamKey = Rig.Key;
        vm.ServerUrl = "rtmp://example.tes/live";
        Assert.Equal(string.Empty, w.KeyBox.Password);
        vm.ServerUrl = "rtmp://example.te/live";
        Assert.NotNull(Shown(w, w.KeyFields, "kept until you close PulseCast"));
        vm.ServerUrl = "rtmp://example.test/live";
        Assert.Equal(Rig.Key, w.KeyBox.Password);
        Assert.Null(Shown(w, w.KeyFields, "kept until you close PulseCast"));

        vm.IsAdvancedOpen = true;
        vm.OpenSettings.Execute(null);
        vm.AlsoSendTo = OutputDestination.Twitch;
        vm.AlsoStreamKey = Rig.Key;
        vm.AlsoSendTo = OutputDestination.YouTube;
        Assert.NotNull(Shown(w, w.AlsoDetails, "kept until you close PulseCast"));
        w.Close();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeletingAKeySavedElsewhere_AsksFirst(bool also) => Run(rig =>
    {
        var slot = also ? StreamKeySlot.Also : StreamKeySlot.Primary;
        var vm = rig.Open(developer: false);
        var w = new MainWindow(vm);
        vm.IsAdvancedOpen = true;
        if (also) vm.OpenSettings.Execute(null);
        void Go(string d) { if (also) vm.AlsoSendTo = d; else vm.Destination = d; }
        Go(OutputDestination.Twitch);
        var box = also ? w.AlsoKeyBox : w.KeyBox;
        var fields = also ? w.AlsoDetails : w.KeyFields;
        Layout(w);
        var toggle = fields.Children.OfType<CheckBox>().Single();
        box.Password = Rig.Key;
        toggle.IsChecked = true;
        Go(OutputDestination.YouTube);
        Assert.NotNull(Shown(w, fields, "saved"));

        toggle.IsChecked = false;
        Rig.Pump();
        Assert.True(StreamKeyStore.MayExist(slot));
        Assert.True(toggle.IsChecked);
        Click(w, fields, "Keep key");
        Assert.True(StreamKeyStore.MayExist(slot));

        // Moving on drops the question.
        toggle.IsChecked = false;
        Go(OutputDestination.Twitch);
        Go(OutputDestination.YouTube);
        Layout(w);
        Assert.DoesNotContain(Descendants(fields).OfType<Button>(), b => Equals(b.Content, "Delete key") && Visible(b));

        toggle.IsChecked = false;
        Click(w, fields, "Delete key");
        Assert.False(StreamKeyStore.MayExist(slot));
        Assert.False(toggle.IsChecked);
        w.Close();
    });
}
