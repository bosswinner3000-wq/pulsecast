using PulseCast.App.Capture;
using PulseCast.App.Services;
using PulseCast.App.Tests.Fakes;
using PulseCast.Studio.ViewModels;
using Xunit;

namespace PulseCast.Studio.Tests;

[Collection("WPF")]
public class MissingAudioNoticeTests
{
    [Fact]
    public void MissingSoundDevices_IsShownWhileLive() => Sta.Run(() =>
    {
        using var rig = new Rig();
        rig.NextPick = new PickedSource(
            new(CaptureSelectionOutcome.Selected, "Fake display", "test", null),
            new CaptureSourceChoice(64, 36, (_, mixer) => CaptureSessionFactory.Create(
                new FakeVideoCaptureSource(64, 36, 10, 20, 30), null,
                null, mixer)));
        var vm = rig.Open(capture: true);
        vm.StreamKey = Rig.Key;
        Rig.Wait(vm.PickScreenAsync());
        Rig.Until(() => rig.Service.IsPreviewing);

        Rig.Wait(vm.ToggleSessionAsync());
        Rig.Until(() => vm.Status.Contains("You are live"), () => vm.Status);
        Assert.Contains("No microphone or sound output found", vm.Sound.Notice);
    });
}
