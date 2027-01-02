using System.IO;
using System.Windows;
using System.Windows.Controls;
using PulseCast.App.Capture;
using PulseCast.App.Capture.Camera;
using PulseCast.App.Services;
using PulseCast.App.Tests.Fakes;
using PulseCast.Studio.ViewModels;
using Xunit;
using static PulseCast.Studio.Tests.Ported;

namespace PulseCast.Studio.Tests;

[Collection("WPF")]
public class AccessFixTests
{
    private const int Busy = unchecked((int)0x800700AA);

    private sealed class CameraRig
    {
        public SimulatedCameraDeviceEnumerator Devices { get; } = SimulatedCameraDeviceEnumerator.CreateDemo();
        public FakeCameraCaptureSourceFactory Factory { get; } = new() { OpenException = CameraCaptureError.Exception(Busy) };
        public CameraDeviceHub Hub { get; }
        public StreamService Service { get; }
        public ShellViewModel Vm { get; }
        public SourcesViewModel Sources => Vm.SourcePanel;
        public PreviewLayer Layer { get; }
        public CameraDeviceInfo Webcam { get; }

        public CameraRig(Rig rig)
        {
            // Not the preselected one, so picking it counts as a choice.
            Webcam = Devices.Enumerate().First(d => d.Kind == CameraDeviceKind.Webcam) with { Id = "sim-other-webcam", PlainName = "Other webcam" };
            Devices.Add(Webcam);
            Hub = new CameraDeviceHub(Devices, new SimulatedCameraHotPlugWatcher());
            Service = new StreamService(_ => throw new InvalidOperationException("No FFmpeg here."), Hub, Factory);
            Vm = rig.Open(service: Service);
            Sources.Layout = NamedLayoutCatalog.Get(NamedLayoutKind.ScreenAndCamera);
            Sources.Camera = Sources.Cameras.First(c => c.Item.Id == Webcam.Id);
            Layer = Service.Layers.Layers.First(l => l.Kind == PreviewLayerKind.CameraStub);
            Rig.Wait(Vm.PickScreenAsync());
            Rig.Until(() => Service.IsPreviewing && Layer.CaptureIssue is not null);
            Rig.Pump();
        }
    }

    private static Button Find(DependencyObject root, string label) =>
        Assert.Single(Descendants(root).OfType<Button>(), b => Equals(b.Content, label));

    private static TextBlock Bound(DependencyObject root, string path) =>
        Descendants(root).OfType<TextBlock>().Single(t =>
            t.GetBindingExpression(TextBlock.TextProperty)?.ParentBinding.Path?.Path == path);

    // U14

    [Fact]
    public void FailedCamera_IsMarkedAndCanBeRetried() => Run(rig =>
    {
        var c = new CameraRig(rig);
        var w = new MainWindow(c.Vm);
        Layout(w);
        Assert.StartsWith("No video: ", c.Sources.Selected!.Label);
        Assert.Contains("Try again", c.Sources.LayerNote);
        var retry = Find(w.SourcesEditor, "Try again");
        Assert.Equal(Visibility.Visible, retry.Visibility);

        c.Factory.OpenException = null;
        retry.Command.Execute(null);
        Rig.Until(() => c.Layer.HasLiveCapture, () => c.Sources.LayerNote);
        Rig.Pump();
        Assert.Equal(c.Webcam.Id, c.Layer.BoundDeviceId);
        Assert.DoesNotContain("No video", c.Sources.Selected!.Label);
        Assert.Equal(Visibility.Collapsed, retry.Visibility);
        w.Close();
    });

    [Theory]
    [InlineData("TimeoutException: Capture named pipes did not connect within 15 seconds.")]
    [InlineData("InvalidOperationException: FFmpeg exited during capture pipe connect (code 1).")]
    [InlineData("InvalidOperationException: Video pipe missing.")]
    public void PipeFailures_UseTheVideoMessage(string raw) =>
        Assert.Equal(PlainMessages.VideoFailed, PlainMessages.Describe(raw));

    [Fact]
    public void UnknownExceptions_AreReplaced_AndValidationStays()
    {
        var plain = PlainMessages.Describe("COMException: 0x80004005 internal detail");
        Assert.DoesNotContain("0x80004005", plain);
        Assert.Contains("try again", plain, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Bitrate must be between 500 and 50000 kbps.", PlainMessages.Describe("Bitrate must be between 500 and 50000 kbps."));
        Assert.Equal(VerticalRecording.StartFailedMessage, PlainMessages.Describe("InvalidOperationException: " + VerticalRecording.StartFailedMessage));
        Assert.Equal("Capture stopped while starting. Try again.",
            PlainMessages.Describe("InvalidOperationException: Capture stopped while starting. Try again."));
    }

    [Fact]
    public void CameraRetry_DoesNothingWhileEverythingIsHidden() => Run(rig =>
    {
        var c = new CameraRig(rig);
        var refreshes = 0;
        c.Hub.Changed += () => Interlocked.Increment(ref refreshes);
        c.Factory.OpenException = null;

        c.Vm.HideEverything.Execute(null);
        c.Layer.SetCaptureIssue("Camera disconnected.");
        Assert.False(c.Sources.CanRetryCamera);
        c.Sources.RetryCamera.Execute(null);
        Rig.Wait(c.Sources.CameraRetry);
        Rig.Until(() => !c.Service.IsPreviewing);
        Assert.Equal(0, refreshes);
        Assert.Empty(c.Factory.Opened);
        Assert.True(c.Vm.IsHidden && c.Service.Preview.IsPrivacyCoverVisible);
    });

    [Fact]
    public void CameraRetry_KeepsWaitingForAnUnpluggedChosenCamera() => Run(rig =>
    {
        var c = new CameraRig(rig);
        c.Factory.OpenException = null;
        c.Devices.Remove(c.Webcam.Id);
        Refresh(c.Hub);
        Assert.False(c.Layer.IsBoundToDevice);
        Assert.True(c.Sources.CanRetryCamera);

        c.Sources.RetryCamera.Execute(null);
        Rig.Wait(c.Sources.CameraRetry);
        Rig.Pump();
        Assert.False(c.Layer.IsBoundToDevice);
        Assert.Equal(c.Webcam.Id, c.Service.Layouts.PreferredWebcamId);
        Assert.Equal(c.Webcam.Id, c.Sources.Controller.ChosenCameraId);
        Assert.Empty(c.Factory.Opened);

        c.Devices.Add(c.Webcam);
        c.Sources.RetryCamera.Execute(null);
        Rig.Wait(c.Sources.CameraRetry);
        Rig.Until(() => c.Layer.HasLiveCapture, () => c.Sources.LayerNote);
        Assert.Equal(c.Webcam.Id, c.Layer.BoundDeviceId);
    });

    [Fact]
    public void CameraMessages_PointToTryAgain()
    {
        foreach (var code in new[] { unchecked((int)0x80070005), Busy, unchecked((int)0x80070002), unchecked((int)0x80004005) })
            Assert.Contains("Try again", SourcesViewModel.CameraIssue(CameraCaptureError.UserMessage(code)));
    }

    [Fact]
    public void UnexpectedError_KeepsRedactedDetailInDiagnostics() => Run(rig =>
    {
        var vm = rig.OpenReady(failLaunch: true);
        Assert.False(vm.HasErrorDetail);
        Rig.Wait(vm.ToggleSessionAsync());
        Rig.Pump();
        Assert.Contains(PlainMessages.Unexpected, vm.Status);
        Assert.DoesNotContain("launch failed", vm.Status);
        Assert.Contains("launch failed", vm.ErrorDetail);
        Assert.DoesNotContain(Rig.Key, vm.ErrorDetail);
    });

    // U15

    [Fact]
    public void LiveRegions_AnnounceWhenTheirTextChanges() => Run(rig =>
    {
        rig.Advanced = new AdvancedHost { LoadLicenses = () => null, OpenReports = () => false, RemoteBindAddress = "127.0.0.1" };
        var vm = rig.Open();
        var w = new MainWindow(vm);
        var heard = new List<TextBlock>();
        PulseCast.Studio.Controls.LiveRegions.Observer = heard.Add;
        try
        {
            vm.IsSettingsOpen = vm.IsAdvancedOpen = vm.IsReplayOn = true;
            Layout(w);
            heard.Clear();

            vm.Maintenance.OpenReports.Execute(null);
            vm.Advanced.ReplaySecondsText = "1";
            vm.Advanced.Commit();
            Layout(w);
            Assert.Contains(Bound(w.AboutToolsHost, "Maintenance.ReportsMessage"), heard);
            Assert.Contains(Bound(w.AdvancedHost, "Advanced.ReplayError"), heard);

            vm.CloseSettings.Execute(null);
            heard.Clear();
            vm.HideEverything.Execute(null);
            Layout(w);
            Assert.Single(heard, t => t == w.StatusText);
        }
        finally { PulseCast.Studio.Controls.LiveRegions.Observer = null; }
        w.Close();
    });

    [Fact]
    public void HighlightedDropdownItem_HasAnAccentBorder() => Run(rig =>
    {
        var w = new MainWindow(rig.Open());
        var style = (Style)w.FindResource(typeof(ComboBoxItem));
        var template = (ControlTemplate)style.Setters.OfType<Setter>().Single(s => s.Property == Control.TemplateProperty).Value;
        var trigger = template.Triggers.OfType<Trigger>().Single(t => t.Property == ComboBoxItem.IsHighlightedProperty);
        var border = Assert.Single(trigger.Setters.OfType<Setter>(), s => s.Property == Border.BorderBrushProperty);
        Assert.Equal("AccentBrush", ((DynamicResourceExtension)border.Value).ResourceKey);
        w.Close();
    });

    // U16

    [Fact]
    public void Summary_LeadsWithTheFileName_AndGivesTheSecondDestinationItsOwnLine() => Run(rig =>
    {
        var vm = rig.Open();
        var w = new MainWindow(vm);
        vm.RecordingPath = @"C:\Users\Streamer\Videos\PulseCast\recording-20270102-030405.mp4";
        vm.SaveCopy = true;
        vm.AlsoSendTo = OutputDestination.YouTube;
        Layout(w);
        Assert.StartsWith("Recording file: recording-20270102-030405.mp4", vm.Summary);
        var also = Assert.Single(Descendants(w.DestinationBody).OfType<TextBlock>(),
            t => t.Text == "Also sending a vertical version to YouTube.");
        Assert.True(Bounds(w, w.DestinationPanel).Contains(Bounds(w, also)));
        Assert.True(Bounds(w, w.DestinationPanel).Contains(Bounds(w, Find(w.Root, "Change folder"))));
        Assert.True(Bounds(w, w.DestinationPanel).Contains(Bounds(w, Find(w.Root, "Open folder"))));
        w.Close();
    });

    [Fact]
    public void OpenedSections_ScrollIntoView() => Run(rig =>
    {
        var vm = rig.Open();
        var w = new MainWindow(vm);
        vm.SourcePanel.Add(SourceKind.Text);
        vm.Sound.ToggleFilters.Execute(null);
        Layout(w);
        vm.SourcePanel.ToggleAdd.Execute(null);
        Layout(w);
        Layout(w);
        var first = Descendants(w.SourcesEditor).OfType<Button>().First(b => b.DataContext is SourcesViewModel.AddChoice);
        Assert.True(Bounds(w, w.SourcesBody).Contains(Bounds(w, first)));

        vm.SourcePanel.ToggleAdd.Execute(null);
        Layout(w);
        w.SourcesBody.ScrollToTop();
        Layout(w);
        vm.SourcePanel.ToggleAdjust.Execute(null);
        Layout(w);
        Layout(w);
        var top = Bounds(w, w.SourcesEditor.AdjustSection).Top;
        Assert.InRange(top, Bounds(w, w.SourcesBody).Top - 1, Bounds(w, w.SourcesBody).Top + 10);
        w.Close();
    });

    private sealed class FakeFolders : PulseCast.Studio.Views.IRecordingFolders
    {
        public string? Next;
        public string? Opened;
        public string? Pick(string current) => Next;
        public bool Open(string folder) { Opened = folder; return true; }
    }

    [Fact]
    public void FolderButtons_ChangeAndOpenTheRecordingsFolder() => Run(rig =>
    {
        var vm = rig.OpenReady();
        var folders = new FakeFolders();
        vm.RecordingFolders = folders;
        vm.SaveCopy = true;
        var before = Path.Combine(rig.Dir, "show.mp4");
        vm.RecordingPath = before;

        vm.ChangeRecordingFolder.Execute(null);
        Assert.Equal(before, vm.RecordingPath);

        folders.Next = Path.Combine(rig.Dir, "clips");
        vm.ChangeRecordingFolder.Execute(null);
        Assert.Equal(Path.Combine(folders.Next, "show.mp4"), vm.RecordingPath);
        Assert.Equal(vm.RecordingPath, ConfigurationService.Load().LocalRecordingPath);

        vm.OpenRecordingFolder.Execute(null);
        Assert.Null(folders.Opened);
        Assert.Contains("will be created", vm.Status);
        Directory.CreateDirectory(folders.Next);
        vm.OpenRecordingFolder.Execute(null);
        Assert.Equal(folders.Next, folders.Opened);

        Rig.Wait(vm.ToggleSessionAsync());
        Assert.False(vm.ChangeRecordingFolder.CanExecute(null));
        Assert.True(vm.OpenRecordingFolder.CanExecute(null));
        Rig.Wait(vm.ToggleSessionAsync());
    });

    [Fact]
    public void ShortScreens_FitTheWindow_AndKeepControlsReachable() => Run(rig =>
    {
        var vm = rig.Open();
        var w = new MainWindow(vm);
        Layout(w);
        Assert.Equal(ScrollBarVisibility.Disabled, w.ShellScroll.VerticalScrollBarVisibility);

        w.FitToWorkArea(new Size(1093, 420));
        Assert.Equal(420, w.MinHeight);
        Assert.Equal(420, w.Height);
        Assert.Equal(880, w.MinWidth);

        vm.Sound.ToggleFilters.Execute(null);
        Layout(w, 864, 380);
        Layout(w, 864, 380);
        var screen = new Rect(0, 0, 864, 380);
        Assert.True(screen.Contains(Bounds(w, w.StatusText)));
        Assert.True(screen.Contains(Bounds(w, w.SettingsButton)));
        Assert.True(w.ShellScroll.ScrollableHeight > 0);
        Assert.True(Bounds(w, w.DestinationPanel).Contains(Bounds(w, w.GoLiveButton)));
        Assert.True(w.MixerScroll.ActualHeight <= 110);

        w.GoLiveButton.BringIntoView();
        Layout(w, 864, 380);
        Assert.True(screen.Contains(Bounds(w, w.GoLiveButton)));
        Assert.True(screen.Contains(Bounds(w, w.StatusText)));
        w.Close();
    });
}
