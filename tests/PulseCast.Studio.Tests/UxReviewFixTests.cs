using System.IO;
using System.Net;
using System.Reflection;
using PulseCast.App.Capture;
using PulseCast.App.Capture.Phone;
using PulseCast.App.Models;
using PulseCast.App.Services;
using PulseCast.App.Validation;
using PulseCast.Studio.ViewModels;
using Xunit;
using static PulseCast.Studio.Tests.Ported;

namespace PulseCast.Studio.Tests;

[Collection("WPF")]
public class UxReviewFixTests
{
    private static T Field<T>(object owner, string name) =>
        (T)owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;

    [Fact]
    public void RecordingWithALiveSecondDestination_IsCalledLive() => Run(rig =>
    {
        var vm = rig.OpenReady();
        vm.AskBeforeClosing = true;
        vm.Destination = OutputDestination.RecordToThisPc;
        vm.RecordingPath = Path.Combine(rig.Dir, "show.mp4");
        vm.AlsoSendTo = OutputDestination.RecordToThisPc;
        Assert.Equal("Start recording", vm.GoLiveLabel);
        Assert.True(vm.Commands.Surface.SnapshotStatus().RecordOnly);

        vm.AlsoSendTo = OutputDestination.Twitch;
        Assert.Equal("Twitch", vm.Commands.Surface.SnapshotStatus().ServiceName);

        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        vm.AlsoSendTo = OutputDestination.LocalTest;
        vm.AlsoStreamKey = Rig.Key;
        Assert.Contains(nameof(ShellViewModel.GoLiveLabel), raised);
        Assert.Equal("Go live", vm.GoLiveLabel);
        Assert.False(vm.IsStreaming);
        var status = vm.Commands.Surface.SnapshotStatus();
        Assert.False(status.RecordOnly);
        Assert.Equal("Not streaming", status.StreamStatusPlain);

        Rig.Wait(vm.ToggleSessionAsync());
        Rig.Until(() => vm.Badge is "LIVE" or "REC", () => vm.Status);
        Assert.Equal("LIVE", vm.Badge);
        Assert.Equal("Stop streaming", vm.GoLiveLabel);
        Assert.Equal("Hide and end stream", vm.HideLabel);
        Assert.Contains("live", vm.Status);
        Assert.True(vm.HoldClose());
        Assert.Equal("End streaming and close?", vm.Confirmation.Title);
        vm.HideEverything.Execute(null);
        Rig.Until(() => vm.IsEditing && vm.Status.Contains("ended"), () => vm.Status);
        Assert.Contains("Stream ended", vm.Status);
    });

    [Fact]
    public void RemoteConfirmation_ClosesWhenTheSecondDestinationChanges() =>
        Assert.Contains("status.alsoSendTo !== last.alsoSendTo",
            RemoteControlPage.RenderHtml(new RemoteControlPageModel("AB12CD", ["Screen"])));

    [Fact]
    public void UnusableRecordingFolder_SaysWhatToCheck() => Run(rig =>
    {
        var vm = rig.OpenReady();
        vm.Destination = OutputDestination.RecordToThisPc;
        var file = Path.Combine(rig.Dir, "notes.txt");
        File.WriteAllText(file, "x");
        vm.RecordingPath = Path.Combine(file, "a.mp4");
        Rig.Wait(vm.ToggleSessionAsync());
        Rig.Until(() => vm.IsEditing && vm.Status.StartsWith("Could not continue"), () => vm.Status);
        Assert.Contains("recording folder", vm.Status);
        Assert.DoesNotContain(PlainMessages.Unexpected, vm.Status);
    });

    [Theory]
    [InlineData(@"C:\Videos\a?b\show.mp4")]
    [InlineData(@"C:\Videos\sh*w.mp4")]
    [InlineData(@"C:\Videos\sh:w.mp4")]
    [InlineData(@"C:\Videos\<show>.mp4")]
    public void InvalidCharactersInAPathSegment_AreRejected(string path) =>
        Assert.Equal("Local recording path contains invalid characters.", Validate(path));

    [Theory]
    [InlineData(@"C:\Videos\O'Brien & co\show.mp4")]
    [InlineData(@"\\nas\share\show.mp4")]
    [InlineData(@"\\?\C:\Videos\show.mp4")]
    [InlineData("show.mp4")]
    public void OrdinaryRecordingPaths_StayValid(string path) => Assert.Null(Validate(path));

    private static string? Validate(string path) =>
        StreamConfigValidator.ValidateRecording(new StreamConfig { RecordLocally = true, LocalRecordingPath = path });

    [Fact]
    public void RemoteHide_WhileShowPreviewWaits_KeepsEverythingHidden() => Run(rig =>
    {
        var vm = rig.Open(capture: true);
        Rig.Wait(vm.PickScreenAsync());
        Rig.Until(() => rig.Service.IsPreviewing);
        vm.Commands.Surface.SetPrivacyOff(true);
        Rig.Until(() => vm.ShowPreviewAgain.CanExecute(null));
        var session = Field<StreamSessionController>(vm, "_session");
        Rig.Wait(session.PreviewSettled);

        var gate = Field<SemaphoreSlim>(rig.Service, "_gate");
        gate.Wait();
        try
        {
            vm.ShowPreviewAgain.Execute(null);
            Assert.False(session.PreviewSettled.IsCompleted);
            vm.Commands.Surface.SetPrivacyOff(true);
        }
        finally { gate.Release(); }

        Rig.Wait(session.PreviewSettled);
        Rig.Pump();
        Assert.True(vm.IsHidden);
        Assert.True(rig.Service.Preview.IsPrivacyCoverVisible);
    });

    private static void StartPhone(ShellViewModel vm, StreamService service)
    {
        service.PhoneCamera = new PhoneCameraHost(service.PhoneCamera.Feed, service.Cameras,
            new LocalHttpsCertificate(AppDataPaths.DataDirectory), () => IPAddress.Loopback, port: 0);
        vm.SourcePanel.Add(SourceKind.YourPhone);
        vm.SourcePanel.UseMyPhone.Execute(null);
        Assert.True(service.PhoneCamera.IsRunning);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HotkeyMute_AfterRestart_KeepsTheHandMutedMicrophoneMuted(bool handMutedPhone) => Run(rig =>
    {
        var vm = rig.OpenReady();
        var service = rig.Service;
        StartPhone(vm, service);
        (handMutedPhone ? service.Mixer.Phone : service.Mixer.Microphone).IsMuted = true;
        vm.Commands.Surface.ToggleMute();
        Assert.True(service.Mixer.Microphone.IsMuted && service.Mixer.Phone.IsMuted);
        vm.OpenSettings.Execute(null);
        vm.CloseSettings.Execute(null);
        service.PhoneCamera.Stop();
        Rig.Wait(vm.ShutdownAsync());

        var next = rig.Open();
        var mixer = rig.Service.Mixer;
        Assert.True(mixer.Microphone.IsMuted && mixer.Phone.IsMuted);
        StartPhone(next, rig.Service);
        next.Commands.Surface.ToggleMute();
        rig.Service.PhoneCamera.Stop();
        Assert.Equal(!handMutedPhone, mixer.Microphone.IsMuted);
        Assert.Equal(handMutedPhone, mixer.Phone.IsMuted);
    });
}
