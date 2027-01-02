using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PulseCast.App.Capture;
using PulseCast.App.Capture.Phone;
using PulseCast.App.Models;
using PulseCast.App.Services;
using PulseCast.Studio.ViewModels;
using Xunit;

namespace PulseCast.Studio.Tests;

[Collection("WPF")]
public class ParityTests
{
    private static void Run(Action<Rig> test) => Sta.Run(() =>
    {
        using var rig = new Rig();
        test(rig);
    });

    private static void Layout(MainWindow w)
    {
        for (var i = 0; i < 2; i++)
        {
            Rig.Pump();
            w.Root.Measure(new Size(864, 600));
            w.Root.Arrange(new Rect(0, 0, 864, 600));
            w.Root.UpdateLayout();
        }
    }

    private static void Save(ShellViewModel vm)
    {
        vm.OpenSettings.Execute(null);
        vm.CloseSettings.Execute(null);
    }

    [Fact]
    public void Fade_IsChosenUsedAndSaved() => Run(rig =>
    {
        var vm = rig.Open();
        var w = new MainWindow(vm);
        vm.IsAdvancedOpen = true;
        vm.IsStudioModeOn = true;
        vm.OpenSettings.Execute(null);
        Layout(w);
        var box = MainWindow.Part<ComboBox>(w.AdvancedHost, "TransitionBox")!;
        Assert.Equal("Cut", box.SelectedItem);
        box.SelectedItem = "Fade";
        vm.CloseSettings.Execute(null);
        Assert.Equal("Fade", ConfigurationService.Load().StudioTransition);

        vm.IsStudioModeOn = false;
        vm.IsStudioModeOn = true;
        vm.UpNext.Next = NamedLayoutCatalog.Get(NamedLayoutKind.Camera);
        vm.ShowThisNow.Execute(null);
        Assert.Equal(StudioTransition.Fade, rig.Service.Studio.LastAppliedTransition);

        var again = rig.Open();
        Assert.Equal("Fade", again.UpNext.Transition);
        Assert.Equal(StudioTransition.Fade, rig.Service.Studio.Transition);
        w.Close();
    });

    [Fact]
    public void CertificateFile_IsGoneAndVerificationStaysOn() => Run(rig =>
    {
        ConfigurationService.Save(new StreamPreferences { TlsCaFilePath = @"C:\missing\ca.pem" });
        var vm = rig.OpenReady();
        Assert.True(vm.TlsVerify);
        Rig.Wait(vm.ToggleSessionAsync());
        Assert.Equal(StreamStatus.Running, rig.Service.Status);
        Assert.DoesNotContain("ca_file", rig.Service.LaunchArgumentsRedacted);
        Assert.True(string.IsNullOrEmpty(ConfigurationService.Load().TlsCaFilePath));
    });

    [Fact]
    public void VerticalRecording_HidesPublishFieldsAndReportsTheFile() => Run(rig =>
    {
        var vm = rig.OpenReady();
        var w = new MainWindow(vm);
        vm.AlsoSendTo = OutputDestination.YouTube;
        Rig.Pump();
        Assert.Equal(Visibility.Visible, w.AlsoDetails.Visibility);
        vm.AlsoSendTo = OutputDestination.RecordToThisPc;
        Rig.Pump();
        Assert.Equal(Visibility.Collapsed, w.AlsoDetails.Visibility);
        Assert.Contains(VerticalRecording.FolderFor(vm.RecordingPath), vm.AlsoNote);
        vm.RecordingPath = System.IO.Path.Combine(rig.Dir, "clips", "main.mp4");
        Assert.Contains("clips", vm.AlsoNote);
        vm.RecordingPath = System.IO.Path.Combine(rig.Dir, "vertical canvas", "main.mp4");
        Assert.Contains(System.IO.Path.Combine(rig.Dir, "vertical canvas"), vm.AlsoNote);
        vm.RecordingPath = System.IO.Path.Combine(rig.Dir, "clips", "main.mp4");

        rig.Service.Lanes.EnableAlso(vm.AlsoSendTo);
        rig.Service.Lanes.Also!.SetRecordingNote("Saved to vertical-1.mp4");
        Rig.Until(() => vm.Status.Contains("vertical-1.mp4"), () => vm.Status);
        w.Close();
    });

    [Fact]
    public void PrimaryLaneTrouble_ReplacesTheLiveText() => Run(rig =>
    {
        var vm = rig.OpenReady();
        vm.AlsoSendTo = OutputDestination.LocalTest;
        vm.AlsoStreamKey = "second-dummy-key";
        Rig.Wait(vm.ToggleSessionAsync());
        Assert.True(vm.IsRunning, vm.Status);
        Rig.Until(() => rig.Service.Lanes.Also is { Status: StreamStatus.Running }, () => vm.Status);

        rig.Service.Lanes.Primary.SetFailed("refused " + Rig.Key);
        Rig.Until(() => vm.Status.Contains("main output has a problem"), () => vm.Status);
        Assert.DoesNotContain(Rig.Key, vm.Status);
        Assert.DoesNotContain(Rig.Key, vm.PrimaryLaneStatus);
        Assert.Contains("Failed", vm.PrimaryLaneStatus);
    });

    [Fact]
    public void VerticalPreview_ShowsDragsAndHides() => Run(rig =>
    {
        var vm = rig.Open();
        var w = new MainWindow(vm);
        var s = vm.SourcePanel;
        s.Add(SourceKind.Text);
        var layer = rig.Service.Layers.Selected!;
        var x = layer.X;
        Layout(w);
        w.VerticalToggle.IsChecked = true;
        Assert.True(rig.Service.Vertical.Enabled && s.EditVertical);
        var p = rig.Service.Vertical.EnsurePlacement(layer);
        (p.X, p.Y, p.Width, p.Height) = (0.2f, 0.2f, 0.5f, 0.2f);

        Layout(w);
        Assert.True(w.PreviewSurface.ActualHeight > w.PreviewSurface.ActualWidth);
        var o = w.LayerHandles;
        var start = new Point(0.45 * o.ActualWidth, 0.3 * o.ActualHeight);
        Assert.True(o.BeginDrag(start));
        o.DragTo(new Point(start.X + o.ActualWidth / 10, start.Y));
        o.EndDrag();
        Assert.Equal(0.3f, rig.Service.Vertical.EnsurePlacement(layer).X, 2);
        Assert.Equal(x, layer.X);

        Rig.Wait(vm.PickScreenAsync());
        Rig.Until(() => w.Preview.HasFrame, () => vm.PreviewMessage);
        Assert.Same(rig.Service.VerticalPreview, vm.Preview);
        Assert.True(w.Preview.Source.Height > w.Preview.Source.Width);

        vm.IsStudioModeOn = true;
        Layout(w);
        Assert.True(w.PreviewSurface.ActualHeight > 40);

        vm.HideEverything.Execute(null);
        vm.IsVerticalPreview = false;
        vm.IsVerticalPreview = true;
        Rig.Pump();
        Assert.False(w.Preview.HasFrame);
        Assert.True(rig.Service.VerticalPreview.IsPrivacyCoverVisible);
        w.Close();
    });

    [Fact]
    public void PhoneRenewalError_ShowsWithAnotherSourceSelected() => Run(rig =>
    {
        IPAddress? address = IPAddress.Loopback;
        var service = new StreamService(_ => throw new InvalidOperationException());
        service.PhoneCamera = new PhoneCameraHost(service.PhoneCamera.Feed, service.Cameras,
            new LocalHttpsCertificate(AppDataPaths.DataDirectory), () => address, port: 0);
        var vm = rig.Open(service: service);
        var w = new MainWindow(vm);
        var s = vm.SourcePanel;
        s.UseMyPhone.Execute(null);
        Assert.True(s.IsPhoneRunning, s.PhoneError);
        s.Add(SourceKind.Text);

        service.PhoneCamera.Pairing!.Revoke();
        address = null;
        s.UseMyPhone.Execute(null);
        Layout(w);
        Assert.False(s.IsPhone);
        Assert.Equal(Visibility.Visible, w.SourcesEditor.PhoneErrorText.Visibility);
        Assert.Contains("Wi-Fi", w.SourcesEditor.PhoneErrorText.Text);

        address = IPAddress.Loopback;
        s.UseMyPhone.Execute(null);
        Assert.False(s.HasPhoneError);
        w.Close();
    });

    [Fact]
    public void WhileLive_SoundDelayWorksAndEncoderFallbackShows() => Run(rig =>
    {
        var vm = rig.OpenReady();
        var w = new MainWindow(vm);
        vm.IsAdvancedOpen = true;
        vm.Encoder = EncoderLabels.Nvenc;
        Rig.Wait(vm.ToggleSessionAsync());
        vm.OpenSettings.Execute(null);
        Layout(w);
        Assert.True(vm.IsRunning, vm.Status);
        Assert.True(w.SoundTiming.IsEnabled);
        Assert.True(vm.HasEncoderNote);
        Assert.Contains("graphics encoder", vm.EncoderNote);
        Assert.Contains("graphics encoder", vm.Status);
        w.Close();
    });

    [Fact]
    public void Guide_OffersOtherPlatform() => Run(rig =>
    {
        var vm = rig.Open(app: true);
        Assert.Contains(OutputDestination.CustomRtmp, vm.Guide.Destinations);
        vm.Guide.Destination = OutputDestination.CustomRtmp;
        Assert.Contains("server address", vm.Guide.DoneText);
    });

    [Fact]
    public void Licenses_IncludeQrCoder() => Run(rig =>
    {
        rig.Advanced = new AdvancedHost();
        Assert.Contains(rig.Open().Licenses.Entries, e => e.Title.StartsWith("QRCoder"));
    });

    [Fact]
    public void Shortcuts_LeavePickerNavigationAlone() => Run(_ =>
    {
        var box = new ComboBox();
        Assert.True(WpfHotkeys.IsPickerNavigation(new HotkeyChord(HotkeyKey.Down, HotkeyKey.None), box));
        Assert.False(WpfHotkeys.IsPickerNavigation(new HotkeyChord(HotkeyKey.F9, HotkeyKey.None), box));
        Assert.False(WpfHotkeys.IsPickerNavigation(new HotkeyChord(HotkeyKey.M, HotkeyKey.Control), box));
    });
}
