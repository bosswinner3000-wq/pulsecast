using PulseCast.App.Models;
using PulseCast.App.Services;
using PulseCast.App.Validation;
using PulseCast.Studio.ViewModels;
using Xunit;
using static PulseCast.Studio.Tests.Ported;

namespace PulseCast.Studio.Tests;

[Collection("WPF")]
public class UxIntegrationTests
{
    private const string A = "srt://127.0.0.1:9000";
    private const string B = "srt://127.0.0.1:9100";

    private static ShellViewModel OpenSrt(Rig rig)
    {
        ConfigurationService.Save(new StreamPreferences
        {
            FirstRunCompleted = true,
            Destination = OutputDestination.CustomSrt,
            ServerUrl = A + "?passphrase=dummy-passphrase",
            AlsoSendTo = OutputDestination.CustomSrt,
            AlsoServerUrl = A + "?passphrase=dummy-passphrase"
        });
        var vm = rig.Open();
        vm.Input = ShellViewModel.TestInput;
        vm.StreamKey = Rig.Key;
        vm.AlsoStreamKey = Rig.Key;
        return vm;
    }

    [Fact]
    public void UndoDroppingEncryption_WorksForEachRememberedServer() => Run(rig =>
    {
        var vm = OpenSrt(rig);
        void Use(string url) => vm.ShownServerUrl = vm.ShownAlsoServerUrl = url;
        Use(B);
        vm.SrtPassphrase = vm.AlsoSrtPassphrase = "dummy-passphrase";
        vm.OpenSettings.Execute(null);
        vm.CloseSettings.Execute(null);
        Use(A);
        Assert.True(vm.NeedsSrtPassphrase && vm.AlsoNeedsSrtPassphrase);

        foreach (var url in new[] { A, B })
        {
            Use(url);
            Assert.False(vm.CanUndoSrtDrop);
            vm.SendWithoutEncryption.Execute(null);
            vm.SendAlsoWithoutEncryption.Execute(null);
            Assert.True(vm.CanUndoSrtDrop && vm.CanUndoAlsoSrtDrop);
        }

        Use(A);
        Assert.True(vm.CanUndoSrtDrop && vm.CanUndoAlsoSrtDrop);
        vm.UndoSrtDrop.Execute(null);
        vm.UndoAlsoSrtDrop.Execute(null);
        Assert.True(vm.NeedsSrtPassphrase && vm.AlsoNeedsSrtPassphrase);
        Assert.False(vm.CanUndoSrtDrop || vm.CanUndoAlsoSrtDrop);
        Assert.True(ConfigurationService.Load().SrtEncryptionRequired);
        Assert.True(ConfigurationService.Load().AlsoSrtEncryptionRequired);

        Use(B);
        Assert.False(vm.NeedsSrtPassphrase);
        Assert.True(vm.CanUndoSrtDrop);
        vm.UndoSrtDrop.Execute(null);
        Assert.True(vm.NeedsSrtPassphrase);
        Use(A);
        Assert.True(vm.NeedsSrtPassphrase);
    });

    [Fact]
    public void PassphraseErrors_StayActionable_AndShowBesideTheField() => Run(rig =>
    {
        var vm = OpenSrt(rig);
        Assert.False(vm.HasAlsoError);
        vm.AlsoSrtPassphrase = "short";
        Assert.True(vm.HasAlsoPassphraseError, vm.AlsoError);
        Assert.False(vm.HasAlsoFieldError);
        Assert.Contains("10 to 79", vm.AlsoError);
        vm.AlsoSrtPassphrase = "dummy-passphrase";
        Assert.False(vm.HasAlsoError);
        vm.ShownAlsoServerUrl = "nonsense";
        Assert.True(vm.HasAlsoFieldError);

        var length = StreamConfigValidator.ValidateUrl(A + "?passphrase=short", OutputProtocol.Srt)!;
        foreach (var message in new[] { length, SrtEncryption.RequiredMessage, SrtEncryption.SpellingMessage })
        {
            var plain = PlainMessages.Describe(message);
            Assert.Equal(plain, PlainMessages.Describe("InvalidOperationException: " + message));
        }
    });

    [Fact]
    public void RemoteStatus_FollowsShowPreviewAgain() => Run(rig =>
    {
        var vm = rig.Open(capture: true);
        vm.IsReplayOn = true;
        vm.IsStudioModeOn = true;
        vm.StreamKey = Rig.Key;
        Rig.Wait(vm.PickScreenAsync());
        Rig.Until(() => rig.Service.IsPreviewing);
        var remote = vm.Commands.Surface;
        remote.SetPrivacyOff(true);
        Assert.True(remote.SnapshotStatus().PrivacyOff);

        Rig.Until(() => vm.ShowPreviewAgain.CanExecute(null));
        vm.ShowPreviewAgain.Execute(null);
        Rig.Until(() => !vm.IsHidden && rig.Service.IsPreviewing, () => vm.Status);
        var status = remote.SnapshotStatus();
        Assert.False(status.PrivacyOff);
        Assert.False(status.IsStreaming);
        Assert.Equal("Not streaming", status.StreamStatusPlain);
        Assert.Null(status.Outputs);

        var take = remote.TryBeginCommand("take")!;
        Rig.Wait(take);
        Assert.StartsWith("Nothing is up next", take.Result);
        var replay = remote.TryBeginCommand("save-replay")!;
        Rig.Wait(replay);
        Assert.Equal("Start streaming or recording to save a replay.", replay.Result);

        remote.SetPrivacyOff(true);
        Assert.True(remote.SnapshotStatus().PrivacyOff);
        Assert.True(vm.IsHidden);
    });

    [Fact]
    public void ExpandedSoundPanel_LeavesRoomForShowPreviewAgain() => Run(rig =>
    {
        var vm = rig.Open(capture: true);
        vm.IsReplayOn = true;
        var w = new MainWindow(vm);
        Rig.Wait(vm.PickScreenAsync());
        Rig.Until(() => rig.Service.IsPreviewing);
        vm.HideEverything.Execute(null);
        Rig.Until(() => vm.CanOfferPreview, () => vm.Status);
        vm.Sound.Refresh();
        vm.Sound.ToggleFilters.Execute(null);
        Layout(w);
        Layout(w);
        Assert.True(w.MixerScroll.ActualHeight <= 160);
        var restore = Descendants(w.Root).OfType<System.Windows.Controls.Button>()
            .Single(b => ReferenceEquals(b.Command, vm.ShowPreviewAgain));
        var box = Bounds(w, restore);
        Assert.True(box.Height > 0);
        Assert.True(box.Bottom <= Bounds(w, w.MixerScroll).Top);
        Assert.True(Bounds(w, w.DestinationPanel).Contains(Bounds(w, w.GoLiveButton)));
        Close(vm, w);
    });

    [Fact]
    public void HidingFromRemote_ClosesTheCloseQuestion() => Run(rig =>
    {
        var vm = rig.OpenReady();
        vm.AskBeforeClosing = true;
        Rig.Wait(vm.ToggleSessionAsync());
        Assert.True(vm.HoldClose());
        Assert.False(vm.TryHotkey(HotkeyKey.F8, HotkeyKey.None));
        vm.Commands.Surface.SetPrivacyOff(true);
        Assert.True(vm.IsHidden);
        Rig.Until(() => !vm.Confirmation.IsOpen && vm.IsEditing, () => vm.Status);
    });
}
