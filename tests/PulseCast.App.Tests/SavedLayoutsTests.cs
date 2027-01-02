using System.Text.Json;
using PulseCast.App.Capture;
using PulseCast.App.Capture.Camera;
using PulseCast.App.Models;
using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

[Collection("PulseCastConfigFile")]
public class SavedLayoutsTests : IAsyncLifetime
{
    private const string Webcam = "sim-uvc-webcam";
    private const string Phone = "sim-phone-pixel-uvc";
    private readonly string _dir = Directory.CreateTempSubdirectory("pc-layouts-").FullName;
    private readonly List<StreamService> _services = [];
    private readonly List<SavedLayouts> _stores = [];

    private string FilePath => Path.Combine(_dir, AppDataPaths.LayoutsFileName);

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        _stores.ForEach(s => s.Dispose());
        foreach (var s in _services) await s.DisposeAsync();
        File.Delete(ConfigurationService.ConfigFilePath);
        Directory.Delete(_dir, true);
    }

    private sealed record Run(StreamService Service, CameraLayoutController Cameras, SavedLayouts Store, CameraDeviceHub Hub, string? Notice);

    private Run Launch(SimulatedCameraDeviceEnumerator? devices = null, string[]? secrets = null, TimeSpan? delay = null)
    {
        var hub = new CameraDeviceHub(devices ?? SimulatedCameraDeviceEnumerator.CreateDemo(), new SimulatedCameraHotPlugWatcher());
        var service = new StreamService(_ => throw new InvalidOperationException("No FFmpeg in this test."), hub);
        var cameras = new CameraLayoutController(service);
        var store = new SavedLayouts(service, cameras, FilePath, () => secrets ?? [], delay ?? TimeSpan.FromMinutes(5));
        _services.Add(service);
        _stores.Add(store);
        return new Run(service, cameras, store, hub, store.Load());
    }

    private static CameraDeviceInfo Device(string id, CameraDeviceKind kind = CameraDeviceKind.Webcam) =>
        new(id, id, kind, true, [new CameraCaptureMode(1280, 720, 30, "MJPG")], string.Empty);

    private static SimulatedCameraDeviceEnumerator Only(params CameraDeviceInfo[] devices)
    {
        var e = new SimulatedCameraDeviceEnumerator();
        foreach (var d in devices) e.Add(d);
        return e;
    }

    private static string? Picked(Run run, CameraDeviceItem? previous = null)
    {
        var list = run.Cameras.ListDevices(previous);
        return list.Items[list.SelectedIndex].Id;
    }

    [Fact]
    public void LayoutLayersAndCamera_SurviveRestart()
    {
        var first = Launch();
        Assert.Null(first.Notice);
        var g = first.Service.Layers;
        first.Service.Layouts.Apply(NamedLayoutKind.Camera);
        var cam = g.Layers[0];
        g.SetGeometry(cam.Id, 0.1f, 0.1f, 0.5f, 0.5f);
        first.Service.Layouts.Apply(NamedLayoutKind.ScreenAndCamera);
        var modes = first.Cameras.ListModes(Webcam);
        var mode = modes.Items[^1].Mode!;
        first.Cameras.ApplyCamera(Webcam, mode);
        var text = g.AddFromSource(SourceKind.Text);
        g.SetText(text.Id, "Hello");
        g.SetGeometry(text.Id, 0.2f, 0.3f, 0.4f, 0.2f);
        g.SetOpacity(text.Id, 0.5f);
        g.SetCrop(text.Id, 0.1f, 0.2f, 0f, 0f);
        g.SetVisible(text.Id, false);
        g.MoveEarlier(text.Id);
        first.Service.Vertical.SetCrop(0.1f, 0f, 0.1f, 0f);
        first.Service.Vertical.SetPlacement(text.Id, new VerticalLayerPlacement { X = 0.25f, Y = 0.5f, Width = 0.5f, Height = 0.1f });
        first.Store.Dispose();

        var second = Launch();
        Assert.Null(second.Notice);
        Assert.Equal(NamedLayoutKind.ScreenAndCamera, second.Service.Layouts.Current);
        var layers = second.Service.Layers.Layers;
        Assert.Equal([PreviewLayerKind.Text, PreviewLayerKind.CameraStub], layers.Select(l => l.Kind));
        var t = layers[0];
        Assert.Equal(("Hello", false, 0.5f, 0.2f, 0.3f, 0.2f), (t.TextContent, t.Visible, t.Opacity, t.X, t.Y, t.CropTop));
        Assert.Equal(Webcam, layers[1].BoundDeviceId);
        Assert.Equal(mode.IdentityKey, layers[1].BoundModeKey);
        Assert.Equal(Webcam, Picked(second));
        Assert.Equal(0.1f, second.Service.Vertical.CropLeft);
        Assert.Equal(0.25f, second.Service.Vertical.EnsurePlacement(t).X);

        second.Service.Layouts.Apply(NamedLayoutKind.Camera);
        Assert.Equal(0.5f, layers[1].Width);
    }

    [Fact]
    public void ScreenLayout_KeepsCustomAndAutoHiddenLayers()
    {
        var first = Launch();
        first.Service.Layouts.Apply(NamedLayoutKind.Camera);
        first.Service.Layouts.Apply(NamedLayoutKind.Screen);
        first.Service.Layers.AddFromSource(SourceKind.CaptureCard);
        first.Store.Dispose();

        var second = Launch();
        Assert.Equal(LayoutSession.ScreenCustomHonesty, second.Service.Layouts.HonestyNote);
        Assert.False(second.Service.Layers.Layers[0].Visible);
        Assert.True(second.Service.Layers.Layers[1].Visible);
        second.Service.Layouts.Apply(NamedLayoutKind.Camera);
        Assert.True(second.Service.Layers.Layers[0].Visible);
    }

    [Fact]
    public void CameraOff_StaysOff()
    {
        var first = Launch();
        first.Service.Layouts.Apply(NamedLayoutKind.Camera);
        first.Cameras.ApplyCamera(null, null);
        first.Store.Dispose();

        var second = Launch();
        Assert.True(second.Service.Layouts.CameraExplicitlyUnbound);
        Assert.True(second.Cameras.PhoneLayersExplicitlyUnbound);
        Assert.False(second.Service.Layers.Layers[0].IsBoundToDevice);
        Assert.Null(Picked(second));
    }

    [Fact]
    public void MissingCamera_IsRemembered_AndBindsWhenPluggedIn()
    {
        var first = Launch(Only(Device("cam-a"), Device("cam-b")));
        first.Service.Layouts.Apply(NamedLayoutKind.ScreenAndCamera);
        first.Cameras.ApplyCamera("cam-b", null);
        first.Store.Dispose();

        var second = Launch(Only(Device("cam-a")));
        Assert.Equal(SavedLayouts.MissingCameraNotice, second.Notice);
        Assert.False(second.Service.Layers.Layers[0].IsBoundToDevice);
        Assert.Null(Picked(second));
        second.Service.Layers.AddFromSource(SourceKind.Text);
        second.Store.Dispose();

        var devices = Only(Device("cam-a"));
        var third = Launch(devices);
        Assert.Equal(SavedLayouts.MissingCameraNotice, third.Notice);
        var none = third.Cameras.ListDevices(null).Items[0];
        devices.Add(Device("cam-b"));
        third.Hub.Refresh();
        Assert.Equal("cam-b", third.Service.Layers.Layers[0].BoundDeviceId);
        Assert.Equal("cam-b", Picked(third, none));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void RestoredCamera_UnpluggedMidSession_IsNotReplaced(bool explicitPick, bool presentAtStart)
    {
        var first = Launch(Only(Device("cam-b")));
        first.Service.Layouts.Apply(NamedLayoutKind.ScreenAndCamera);
        if (explicitPick) first.Cameras.ApplyCamera("cam-b", null);
        first.Store.Dispose();

        var devices = Only(Device("cam-a"));
        if (presentAtStart) devices.Add(Device("cam-b"));
        var second = Launch(devices);
        var layer = second.Service.Layers.Layers[0];
        CameraDeviceItem? shown = null;
        string? Refresh()
        {
            second.Hub.Refresh();
            var list = second.Cameras.ListDevices(shown);
            shown = list.Items[list.SelectedIndex];
            return shown.Id;
        }

        Refresh();
        devices.Add(Device("cam-b"));
        Assert.Equal("cam-b", Refresh());
        Assert.Equal("cam-b", layer.BoundDeviceId);

        devices.Remove("cam-b");
        Assert.Null(Refresh());
        Assert.False(layer.IsBoundToDevice);
        second.Service.Layouts.Apply(NamedLayoutKind.Camera);
        Assert.False(layer.IsBoundToDevice);

        devices.Add(Device("cam-b"));
        Assert.Equal("cam-b", Refresh());
        Assert.Equal("cam-b", layer.BoundDeviceId);

        devices.Remove("cam-b");
        Refresh();
        second.Store.Dispose();

        var third = Launch(Only(Device("cam-a"), Device("cam-b")));
        Assert.Equal("cam-b", third.Service.Layers.Layers[0].BoundDeviceId);
        Assert.Equal("cam-b", Picked(third));

        third.Cameras.ApplyCamera("cam-a", null);
        third.Hub.Refresh();
        Assert.Equal("cam-a", third.Service.Layers.Layers[0].BoundDeviceId);
        Assert.Equal("cam-a", Picked(third));
    }

    [Fact]
    public void ChangingMode_KeepsRestoredWebcamHeld()
    {
        var first = Launch(Only(Device("cam-b")));
        first.Service.Layouts.Apply(NamedLayoutKind.Camera);
        first.Store.Dispose();

        var devices = Only(Device("cam-a"), Device("cam-b"));
        var second = Launch(devices);
        var layer = second.Service.Layers.Layers[0];
        second.Cameras.ApplyCamera("cam-b", Device("cam-b").Modes[0]);
        var list = second.Cameras.ListDevices(null);
        devices.Remove("cam-b");
        second.Hub.Refresh();
        Assert.False(layer.IsBoundToDevice);
        list = second.Cameras.ListDevices(list.Items[list.SelectedIndex]);
        Assert.Null(list.Items[list.SelectedIndex].Id);
        devices.Add(Device("cam-b"));
        second.Hub.Refresh();
        Assert.Equal("cam-b", layer.BoundDeviceId);
        Assert.Equal("cam-b", Picked(second, list.Items[list.SelectedIndex]));
    }

    [Fact]
    public void PickingPhone_KeepsRestoredWebcam()
    {
        var first = Launch(Only(Device("cam-b")));
        first.Service.Layouts.Apply(NamedLayoutKind.Camera);
        first.Store.Dispose();

        var second = Launch(Only(Device("cam-a"), Device("cam-b"), Device("phone", CameraDeviceKind.Phone)));
        second.Cameras.ApplyCamera("phone", null);
        Assert.Equal("cam-b", second.Service.Layers.Layers[0].BoundDeviceId);
        Assert.Equal("phone", Picked(second));
    }

    [Fact]
    public void MissingPhone_IsNotReplaced_UntilUserChooses()
    {
        var first = Launch();
        first.Cameras.UseMyPhone(id => first.Cameras.ApplyCamera(id, null));
        first.Store.Dispose();

        var second = Launch(Only(Device("other-phone", CameraDeviceKind.Phone)));
        second.Cameras.RefreshPhoneBindings();
        var layer = second.Service.Layers.Layers[0];
        Assert.False(layer.IsBoundToDevice);

        second.Cameras.ApplyCamera("other-phone", null);
        second.Store.Dispose();
        Assert.DoesNotContain(Phone, File.ReadAllText(FilePath));
    }

    [Fact]
    public void BrowserPhonePairing_KeepsUnrelatedMissingCamera()
    {
        var first = Launch(Only(Device("cam-gone")));
        first.Service.Layouts.Apply(NamedLayoutKind.ScreenAndCamera);
        first.Cameras.ApplyCamera("cam-gone", null);
        first.Store.Dispose();

        var second = Launch(Only());
        second.Service.PhoneCamera = new PulseCast.App.Capture.Phone.PhoneCameraHost(
            second.Service.PhoneCamera.Feed, second.Hub,
            new PulseCast.App.Capture.Phone.LocalHttpsCertificate(_dir), () => System.Net.IPAddress.Loopback, port: 0);
        second.Cameras.UseMyPhone(_ => { });
        second.Hub.SetExtraDevice(PulseCast.App.Capture.Phone.PhoneCameraFeed.Describe(64, 48));
        second.Cameras.RefreshPhoneBindings();
        Assert.Contains(second.Service.Layers.Layers, l => l.BoundDeviceId == PulseCast.App.Capture.Phone.PhoneCameraFeed.DeviceId);
        second.Store.Dispose();
        using var saved = JsonDocument.Parse(File.ReadAllText(FilePath));
        static JsonElement Prop(JsonElement e, string name) =>
            e.EnumerateObject().Single(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Value;
        Assert.Equal("cam-gone", Prop(Prop(saved.RootElement, "Layers")[0], "DeviceId").GetString());

        var third = Launch(Only(Device("cam-gone")));
        Assert.Equal("cam-gone", third.Service.Layers.Layers[0].BoundDeviceId);
    }

    [Fact]
    public void HiddenOrRemovedCamera_StaysThatWayAcrossRefresh()
    {
        var first = Launch();
        first.Service.Layouts.Apply(NamedLayoutKind.Camera);
        first.Service.Layers.SetVisible(first.Service.Layers.Layers[0].Id, false);
        first.Store.Dispose();

        var second = Launch();
        second.Hub.Refresh();
        Assert.False(second.Service.Layers.Layers[0].Visible);
        second.Service.Layers.Remove(second.Service.Layers.Layers[0].Id);
        second.Store.Dispose();

        var third = Launch();
        third.Hub.Refresh();
        Assert.Empty(third.Service.Layers.Layers);
        Assert.Equal("Layout: Camera", third.Service.Layouts.StatusLine);
        third.Service.Layouts.Apply(NamedLayoutKind.Camera);
        Assert.True(Assert.Single(third.Service.Layers.Layers).Visible);
    }

    [Fact]
    public void SavedMode_AppliesWhenModesArriveLater()
    {
        var slow = new CameraCaptureMode(640, 480, 15, "YUY2");
        var full = Device("card", CameraDeviceKind.CaptureCard) with { Modes = [new CameraCaptureMode(1280, 720, 30, "MJPG"), slow] };
        var first = Launch(Only(full));
        first.Service.Layers.AddFromSource(SourceKind.CaptureCard);
        first.Cameras.ApplyCamera("card", slow);
        first.Store.Dispose();

        var devices = Only(full with { Modes = [] });
        var second = Launch(devices);
        var layer = second.Service.Layers.Layers[0];
        Assert.Null(layer.BoundModeKey);
        devices.Add(full);
        second.Hub.Refresh();
        Assert.Equal(slow.IdentityKey, layer.BoundModeKey);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BackgroundListing_DefersMissingNotice(bool present)
    {
        var first = Launch(Only(CameraListingTests.Device(new CameraCaptureMode(1920, 1080, 30, "MJPG"))));
        first.Service.Layouts.Apply(NamedLayoutKind.Camera);
        first.Cameras.ApplyCamera("cam", null);
        first.Store.Dispose();

        using var gate = new ManualResetEventSlim();
        var enumerator = new CameraListingTests.ScriptedEnumerator(() => gate.Wait(TimeSpan.FromSeconds(10)) && present);
        var hub = new CameraDeviceHub(enumerator, new SimulatedCameraHotPlugWatcher(), null, TimeSpan.FromMilliseconds(1));
        var service = new StreamService(_ => throw new InvalidOperationException(), hub);
        _services.Add(service);
        var cameras = new CameraLayoutController(service);
        using var store = new SavedLayouts(service, cameras, FilePath);
        string? later = null;
        store.NoticeReady += n => later = n;
        Assert.Null(store.Load());
        var waiting = cameras.ListDevices(null);
        Assert.True(waiting.Items[0].AwaitingDevices);

        gate.Set();
        await hub.InitialListing.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(present ? null : SavedLayouts.MissingCameraNotice, later);
        Assert.Equal(present ? "cam" : null, service.Layers.Layers[0].BoundDeviceId);
        var list = cameras.ListDevices(waiting.Items[0]);
        Assert.Equal(present ? "cam" : null, list.Items[list.SelectedIndex].Id);
    }

    [Fact]
    public async Task SecretsChanged_RescrubsSavedText()
    {
        var secrets = new string[1];
        var run = Launch(secrets: secrets, delay: TimeSpan.FromMilliseconds(50));
        run.Service.Layers.SetText(run.Service.Layers.AddFromSource(SourceKind.Text).Id, "later-dummy-key");
        run.Store.Save();
        Assert.Contains("later-dummy-key", File.ReadAllText(FilePath));
        secrets[0] = "later-dummy-key";
        run.Store.SecretsChanged();
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(50);
            try { if (!File.ReadAllText(FilePath).Contains("later-dummy-key")) return; }
            catch (IOException) { }
        }

        Assert.Fail("The saved text was not checked again.");
    }

    [Theory]
    [InlineData("")]
    [InlineData("{not json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"Version":1,"Layout":"Nope"}""")]
    [InlineData("""{"Version":1,"Layout":7}""")]
    [InlineData("""{"Version":1,"Layers":null}""")]
    [InlineData("""{"Version":1,"Layers":[null]}""")]
    [InlineData("""{"Version":1,"Layers":[{"Kind":"Text","Rect":null}]}""")]
    [InlineData("""{"Version":1,"Layers":[{"Kind":"Text","Rect":{"X":1e99}}]}""")]
    [InlineData("""{"Version":1,"CameraId":"rtmp://example/live/key"}""")]
    public void CorruptFile_IsSetAside_AndDefaultsLoad(string content)
    {
        File.WriteAllText(FilePath, content);
        var run = Launch();
        Assert.Equal(SavedLayouts.CorruptNotice, run.Notice);
        Assert.Equal(NamedLayoutKind.Screen, run.Service.Layouts.Current);
        Assert.Empty(run.Service.Layers.Layers);
        Assert.Equal(content, File.ReadAllText(FilePath + ".corrupt"));

        run.Service.Layers.AddFromSource(SourceKind.Text);
        Assert.True(run.Store.Save());
        Assert.True(File.Exists(FilePath));
    }

    [Theory]
    [InlineData("""{"Version":1,"Layout":"Screen","Layers":[{"Kind":"Text","Text":"kept"}]}""")]
    [InlineData("not json")]
    public void SafeMode_SkipsSavedLayoutsAndLeavesTheFileAlone(string content)
    {
        File.WriteAllText(FilePath, content);
        SafeMode.IsActive = true;
        try
        {
            var run = Launch();
            Assert.Null(run.Notice);
            Assert.Empty(run.Service.Layers.Layers);
            run.Service.Layers.AddFromSource(SourceKind.Text);
            Assert.True(run.Store.Save());
            run.Store.Dispose();
        }
        finally
        {
            SafeMode.IsActive = false;
        }

        Assert.Equal(content, File.ReadAllText(FilePath));
        Assert.False(File.Exists(FilePath + ".corrupt"));
    }

    [Fact]
    public void NewerOrLockedFile_IsNeverOverwritten()
    {
        const string newer = """{"Version":99,"Layout":"Future"}""";
        File.WriteAllText(FilePath, newer);
        var run = Launch();
        Assert.Equal(SavedLayouts.NewerNotice, run.Notice);
        run.Service.Layers.AddFromSource(SourceKind.Text);
        run.Store.Dispose();
        Assert.Equal(newer, File.ReadAllText(FilePath));

        File.WriteAllText(FilePath, """{"Version":1}""");
        Run locked;
        using (File.Open(FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            locked = Launch();
        }

        Assert.Equal(SavedLayouts.UnavailableNotice, locked.Notice);
        locked.Service.Layers.AddFromSource(SourceKind.Text);
        locked.Store.Dispose();
        Assert.Equal("""{"Version":1}""", File.ReadAllText(FilePath));
    }

    [Fact]
    public void OutOfRangeValues_AreClamped_AndUnknownFieldsDropped()
    {
        File.WriteAllText(FilePath, """{"Version":1,"StreamKey":"dummy-extra","Layers":[{"Kind":"Text","Opacity":5,"Rect":{"X":9,"Y":-3,"Width":4,"Height":0}}]}""");
        var run = Launch();
        var layer = run.Service.Layers.Layers[0];
        Assert.Equal((0f, 0f, 1f, PreviewLayer.MinNormalizedSize, 1f), (layer.X, layer.Y, layer.Width, layer.Height, layer.Opacity));
        run.Service.Layers.SetText(layer.Id, "changed");
        run.Store.Save();
        Assert.DoesNotContain("dummy-extra", File.ReadAllText(FilePath));
    }

    [Fact]
    public void File_NeverHoldsKeysOrDestinations()
    {
        ConfigurationService.Save(new StreamConfig { ServerUrl = "rtmp://ingest.example/live", StreamKey = "dummy-secret-key", Destination = OutputDestination.YouTube });
        var run = Launch(secrets: ["dummy-secret-key"]);
        var g = run.Service.Layers;
        g.SetText(g.AddFromSource(SourceKind.Text).Id, "oops dummy-secret-key");
        g.SetText(g.AddFromSource(SourceKind.Text).Id, "RTMPS://ingest.example/app");
        run.Store.Save();

        var raw = File.ReadAllText(FilePath);
        foreach (var banned in new[] { "dummy-secret-key", "ingest.example", "StreamKey", "ServerUrl", "Destination", "YouTube" })
        {
            Assert.DoesNotContain(banned, raw, StringComparison.OrdinalIgnoreCase);
        }

        using var doc = JsonDocument.Parse(raw);
        Assert.Equal(SavedLayouts.CurrentVersion, doc.RootElement.GetProperty("Version").GetInt32());
    }

    [Fact]
    public async Task Changes_SaveAutomatically_AndUnchangedFileIsLeftAlone()
    {
        Launch().Store.Dispose();
        Assert.False(File.Exists(FilePath));

        const string raw = """{"Version":1,"Layout":"Screen","Layers":[{"Kind":"Text","Text":"update test"}]}""";
        File.WriteAllText(FilePath, raw);
        Launch().Store.Dispose();
        Assert.Equal(raw, File.ReadAllText(FilePath));

        var run = Launch(delay: TimeSpan.FromMilliseconds(100));
        run.Service.Layers.SetText(run.Service.Layers.Layers[0].Id, "autosaved");
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            try { if (File.ReadAllText(FilePath).Contains("autosaved")) return; }
            catch (IOException) { }
            await Task.Delay(20);
        }

        Assert.Fail("The layout was not saved automatically.");
    }

    [Fact]
    public void InstalledBuilds_KeepFileOutsideTheUpdatedFolder()
    {
        Assert.Equal(Path.GetDirectoryName(ConfigurationService.ConfigFilePath), Path.GetDirectoryName(SavedLayouts.DefaultPath));
        var app = Directory.CreateDirectory(Path.Combine(_dir, "current")).FullName;
        File.WriteAllText(Path.Combine(app, AppDataPaths.InstalledMarkerFileName), "1");
        File.WriteAllText(Path.Combine(app, AppDataPaths.LayoutsFileName), "{}");
        var data = AppDataPaths.InstalledDataDirectory(Path.Combine(_dir, "local"));
        Assert.Equal(data, AppDataPaths.Resolve(app, data));
        Directory.Delete(app, true);
        Assert.True(File.Exists(Path.Combine(data, AppDataPaths.LayoutsFileName)));
    }
}
