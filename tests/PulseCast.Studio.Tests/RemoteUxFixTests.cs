using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using PulseCast.App.Capture.Phone;
using PulseCast.App.Services;
using PulseCast.Studio.ViewModels;
using Xunit;
using static PulseCast.Studio.Tests.Ported;

namespace PulseCast.Studio.Tests;

[Collection("WPF")]
public class RemoteUxFixTests
{
    private static JsonElement Call(ShellViewModel vm, string? body = null)
    {
        var host = vm.Remote.Host;
        var request = new LocalLanRequest(body is null ? "GET" : "POST", "/api/remote/" + (body is null ? "status" : "command"),
            "code=" + host.Pairing!.PairingCode, body, "127.0.0.1");
        var task = Task.Run(() => host.Router!.Handle(request));
        Rig.Wait(task);
        Assert.Equal(200, task.Result.StatusCode);
        Assert.DoesNotContain(Rig.Key, task.Result.BodyText);
        Assert.DoesNotContain("://", task.Result.BodyText);
        return JsonDocument.Parse(task.Result.BodyText).RootElement.Clone();
    }

    [Fact]
    public void RemoteQr_IsShown_AndMaskedWhileLive() => Run(rig =>
    {
        UseRemote(rig);
        var vm = rig.OpenReady();
        var w = new MainWindow(vm);
        Layout(w);
        vm.OpenRemote.Execute(null);
        vm.Remote.Toggle.Execute(null);
        Layout(w);
        var qr = MainWindow.Part<Image>(w.RemoteHost, "RemoteQrImage");
        Assert.NotNull(qr);
        Assert.NotNull(qr.Source);
        Assert.Equal(Visibility.Visible, qr.Visibility);
        Assert.True(Bounds(w, qr).Bottom <= 600);

        Rig.Wait(vm.ToggleSessionAsync());
        Layout(w);
        Assert.Null(qr.Source);
        Assert.Equal(Visibility.Collapsed, qr.Visibility);
        vm.Remote.ToggleReveal.Execute(null);
        Layout(w);
        Assert.NotNull(qr.Source);
        vm.Remote.Toggle.Execute(null);
        Layout(w);
        Assert.Null(qr.Source);
        Assert.DoesNotContain("other copy", RemoteViewModel.StartFailed);
        Close(vm, w);
    });

    [Fact]
    public void Status_NamesTheServiceAndRecordOnly() => Run(rig =>
    {
        UseRemote(rig);
        var vm = rig.OpenReady();
        vm.Remote.Toggle.Execute(null);
        vm.Destination = OutputDestination.Twitch;
        Assert.Equal("Twitch", Call(vm).GetProperty("service").GetString());

        vm.Destination = OutputDestination.CustomRtmp;
        vm.ServerUrl = "rtmp://user:secret@example.test/live";
        Assert.False(Call(vm).TryGetProperty("service", out _));

        vm.Destination = OutputDestination.RecordToThisPc;
        var status = Call(vm);
        Assert.True(status.GetProperty("recordOnly").GetBoolean());
        Assert.Equal("Not recording", status.GetProperty("streamStatus").GetString());
    });

    [Fact]
    public void Status_ReportsEachOutput_AndAPlainWarning() => Run(rig =>
    {
        UseRemote(rig);
        var vm = rig.OpenReady();
        vm.AlsoSendTo = OutputDestination.LocalTest;
        vm.AlsoStreamKey = "second-dummy-key";
        vm.Remote.Toggle.Execute(null);
        Rig.Wait(vm.ToggleSessionAsync());
        Rig.Until(() => rig.Service.Lanes.Also is { Status: StreamStatus.Running }, () => vm.Status);
        rig.Service.Lanes.Also!.SetFailed("refused " + Rig.Key);

        var outputs = Call(vm).GetProperty("outputs");
        Assert.Equal("Running", outputs[0].GetProperty("state").GetString());
        Assert.Equal("second", outputs[1].GetProperty("name").GetString());
        Assert.Equal("Failed", outputs[1].GetProperty("state").GetString());

        var session = (StreamSessionController)typeof(ShellViewModel)
            .GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(vm)!;
        session.LoadWarning.PlainText = "Encoder looks overloaded — output is falling behind. Next: Lower video quality.";
        var warning = Call(vm).GetProperty("loadWarning").GetString();
        Assert.Contains("trouble keeping up", warning);
        Assert.Contains("on your PC", warning);
        Rig.Wait(vm.ToggleSessionAsync());
    });

    [Fact]
    public void RefusedCommands_ExplainThemselvesToTheRemote() => Run(rig =>
    {
        UseRemote(rig);
        var vm = rig.OpenReady();
        vm.Remote.Toggle.Execute(null);
        const string take = """{"action":"take"}""";
        Assert.Contains("Studio mode is off", Call(vm, take).GetProperty("commandError").GetString());
        vm.IsStudioModeOn = true;
        Assert.Contains("Choose a layout", Call(vm, take).GetProperty("commandError").GetString());
        Call(vm, """{"action":"apply-layout","layout":"Camera"}""");
        Assert.False(Call(vm, take).TryGetProperty("commandError", out _));

        vm.IsReplayOn = true;
        Assert.Contains("Start streaming or recording", Call(vm, """{"action":"save-replay"}""").GetProperty("commandError").GetString());
    });
}
