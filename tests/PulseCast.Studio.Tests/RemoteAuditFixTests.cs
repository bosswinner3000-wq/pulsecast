using System.Net;
using System.Windows;
using System.Windows.Controls;
using PulseCast.App.Capture;
using PulseCast.App.Capture.Phone;
using PulseCast.App.Services;
using PulseCast.Studio.ViewModels;
using Xunit;
using static PulseCast.Studio.Tests.Ported;

namespace PulseCast.Studio.Tests;

[Collection("WPF")]
public class RemoteAuditFixTests
{
    [Fact]
    public void Remote_BindsOnlyTheLocalAddressByDefault() =>
        Assert.NotEqual("0.0.0.0", new AdvancedHost().RemoteBindAddress);

    [Fact]
    public void RemoteSecrets_AreMaskedWhileLive_UntilAWarnedReveal() => Run(rig =>
    {
        string? copied = null;
        rig.Advanced = new AdvancedHost { RemoteBindAddress = "127.0.0.1", RemotePort = UseRemote(rig), Copy = t => { copied = t; return true; }, LoadLicenses = () => null };
        var vm = rig.OpenReady();
        var w = new MainWindow(vm);
        Layout(w);
        vm.Remote.Toggle.Execute(null);
        var pairing = vm.Remote.Host.Pairing!;
        Assert.Equal(pairing.PairingCode, vm.Remote.Code);

        Rig.Wait(vm.ToggleSessionAsync());
        vm.OpenRemote.Execute(null);
        Layout(w);
        Assert.DoesNotContain(pairing.PairingCode, vm.Remote.Code);
        Assert.DoesNotContain(pairing.PairingCode, vm.Remote.Address);
        Assert.DoesNotContain(pairing.PairingCode, MainWindow.Part<TextBlock>(w.RemoteHost, "CodeText")!.Text);
        Assert.Contains("viewers", vm.Remote.MaskNote, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(Visibility.Visible, MainWindow.Part<Button>(w.RemoteHost, "RevealButton")!.Visibility);

        vm.Remote.CopyAddress.Execute(null);
        Assert.Equal(pairing.RemoteUrl, copied);

        vm.Remote.ToggleReveal.Execute(null);
        Assert.Equal(pairing.PairingCode, vm.Remote.Code);
        Assert.Equal(pairing.RemoteUrl, vm.Remote.Address);

        vm.CloseOverlay.Execute(null);
        Assert.DoesNotContain(pairing.PairingCode, vm.Remote.Code);

        Rig.Wait(vm.ToggleSessionAsync());
        Rig.Until(() => vm.IsEditing);
        Assert.Equal(pairing.PairingCode, vm.Remote.Code);
        Close(vm, w);
    });

    [Fact]
    public void PhoneQr_IsMaskedWhileLive_UntilAWarnedReveal() => Run(rig =>
    {
        var vm = rig.OpenReady();
        var service = rig.Service;
        service.PhoneCamera = new PhoneCameraHost(service.PhoneCamera.Feed, service.Cameras,
            new LocalHttpsCertificate(AppDataPaths.DataDirectory), () => IPAddress.Loopback, port: 0);
        var s = vm.SourcePanel;
        s.Add(SourceKind.YourPhone);
        s.UseMyPhone.Execute(null);
        Assert.True(s.HasPhoneQr);
        var code = service.PhoneCamera.Pairing!.PairingCode;

        Rig.Wait(vm.ToggleSessionAsync());
        Rig.Pump();
        Assert.False(s.HasPhoneQr);
        Assert.DoesNotContain(code, s.PhoneStatus);
        Assert.Contains("viewers", s.PhoneStatus, StringComparison.OrdinalIgnoreCase);
        Assert.True(s.CanRevealPhone);

        s.TogglePhoneReveal.Execute(null);
        Assert.True(s.HasPhoneQr);
        Assert.Contains(code, s.PhoneStatus);
        s.TogglePhoneReveal.Execute(null);
        Assert.False(s.HasPhoneQr);

        // A code renewed before any refresh saw the old one end starts hidden.
        s.TogglePhoneReveal.Execute(null);
        var old = service.PhoneCamera.Pairing!;
        old.Revoke();
        s.UseMyPhone.Execute(null);
        Assert.NotSame(old, service.PhoneCamera.Pairing);
        Assert.True(s.CanRevealPhone);
        Assert.False(s.HasPhoneQr);

        // The hotkey reaches the phone microphone while the phone camera is on.
        vm.Commands.Surface.ToggleMute();
        Assert.True(service.Mixer.Phone.IsMuted);
        Assert.Contains("phone microphone muted", vm.Status);

        Rig.Wait(vm.ToggleSessionAsync());
        Rig.Until(() => vm.IsEditing);
        Assert.True(s.HasPhoneQr);
        Assert.False(s.CanRevealPhone);
        service.PhoneCamera.Stop();
    });

    [Fact]
    public void ExpiredRemote_IsShownAsExpired_AndCanRestart() => Run(rig =>
    {
        UseRemote(rig);
        var vm = rig.Open();
        var now = DateTimeOffset.UtcNow;
        vm.Remote.Host.UtcNow = () => now;
        vm.Remote.Toggle.Execute(null);
        Assert.Contains("30 minutes", vm.Remote.Expiry);
        var before = vm.Remote.Expiry;

        var changed = new List<string?>();
        vm.Remote.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        now += TimeSpan.FromMinutes(10);
        var host = vm.Remote.Host;
        host.Router!.Handle(new LocalLanRequest("GET", "/api/remote/status", "code=" + host.Pairing!.PairingCode, null, "127.0.0.1"));
        vm.Remote.Refresh();
        Assert.NotEqual(before, vm.Remote.Expiry);
        Assert.Contains(nameof(RemoteViewModel.Expiry), changed);

        now += TimeSpan.FromMinutes(31);
        vm.Remote.Refresh();
        Assert.False(vm.Remote.IsOn);
        Assert.Equal("Remote expired", vm.Remote.HeaderLabel);
        Assert.Contains(nameof(RemoteViewModel.HeaderLabel), changed);
        Assert.Contains("expired", vm.Remote.Message);
        Assert.Equal(string.Empty, vm.Remote.Code);

        vm.Remote.Toggle.Execute(null);
        Assert.True(vm.Remote.IsOn);
        Assert.Equal("Remote on", vm.Remote.HeaderLabel);
    });
}
