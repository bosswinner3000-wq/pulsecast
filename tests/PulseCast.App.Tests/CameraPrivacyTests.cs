using PulseCast.App.Capture;
using PulseCast.App.Capture.Camera;
using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

[Collection("PulseCastConfigFile")]
public class CameraPrivacyTests : IAsyncLifetime
{
    private static readonly CameraCaptureMode Fast = new(1280, 720, 30, "MJPG");
    private static readonly CameraCaptureMode Slow = new(640, 480, 15, "YUY2");
    private readonly string _dir = Directory.CreateTempSubdirectory("pc-privacy-").FullName;
    private readonly List<StreamService> _services = [];
    private readonly List<SavedLayouts> _stores = [];

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        _stores.ForEach(s => s.Dispose());
        foreach (var s in _services) await s.DisposeAsync();
        Directory.Delete(_dir, true);
    }

    private sealed record Run(SimulatedCameraDeviceEnumerator Devices, CameraDeviceHub Hub, StreamService Service,
        CameraLayoutController Cameras, SavedLayouts Store)
    {
        public PreviewLayer Slot => Service.Layers.Layers.First(l => l.Kind == PreviewLayerKind.CameraStub);
        public string[] Bound => Service.Layers.Layers.Where(l => l.IsBoundToDevice).Select(l => l.BoundDeviceId!).ToArray();
    }

    private static CameraDeviceInfo Device(string id, CameraDeviceKind kind = CameraDeviceKind.Webcam, string? name = null) =>
        new(id, name ?? id, kind, true, [Fast, Slow], string.Empty);

    private Run Launch(params CameraDeviceInfo[] list)
    {
        var devices = new SimulatedCameraDeviceEnumerator();
        foreach (var d in list) devices.Add(d);
        var hub = new CameraDeviceHub(devices, new SimulatedCameraHotPlugWatcher());
        var service = new StreamService(_ => throw new InvalidOperationException("No FFmpeg in this test."), hub);
        var cameras = new CameraLayoutController(service);
        var store = new SavedLayouts(service, cameras, Path.Combine(_dir, "layouts.json"), () => [], TimeSpan.FromMinutes(5));
        _services.Add(service);
        _stores.Add(store);
        store.Load();
        return new Run(devices, hub, service, cameras, store);
    }

    [Theory]
    [InlineData(CameraDeviceKind.Phone)]
    [InlineData(CameraDeviceKind.CaptureCard)]
    [InlineData(CameraDeviceKind.VirtualCamera)]
    public void OtherDevice_AfterNoCamera_FillsTheSlotAndKeepsTheWebcamOff(CameraDeviceKind kind)
    {
        var run = Launch(Device("cam"), Device("other", kind));
        run.Service.Layouts.Apply(NamedLayoutKind.ScreenAndCamera);
        run.Cameras.ApplyCamera(null, null);
        run.Cameras.ApplyCamera("other", Slow);
        run.Hub.Refresh();
        run.Service.Layouts.Apply(NamedLayoutKind.Camera);
        Assert.Equal(["other"], run.Bound);
        Assert.Equal("other", run.Slot.BoundDeviceId);
        Assert.Equal(Slow.IdentityKey, run.Slot.BoundModeKey);
        run.Store.Dispose();

        var again = Launch(Device("cam"), Device("other", kind));
        Assert.Equal(["other"], again.Bound);
        var list = again.Cameras.ListDevices(null);
        Assert.Equal("other", list.Items[list.SelectedIndex].Id);
        again.Devices.Remove("other");
        again.Hub.Refresh();
        Assert.Empty(again.Bound);
        again.Store.Dispose();

        var missing = Launch(Device("cam"));
        Assert.Empty(missing.Bound);
        missing.Devices.Add(Device("other", kind));
        missing.Hub.Refresh();
        Assert.Equal("other", missing.Slot.BoundDeviceId);

        missing.Cameras.ApplyCamera(null, null);
        missing.Hub.Refresh();
        Assert.Empty(missing.Bound);
        Assert.True(missing.Service.Layouts.CameraExplicitlyUnbound);
    }

    [Fact]
    public void UseMyPhone_AfterNoCamera_KeepsTheWebcamOff()
    {
        var run = Launch(Device("cam"), Device("phone", CameraDeviceKind.Phone));
        run.Service.Layouts.Apply(NamedLayoutKind.Camera);
        run.Cameras.ApplyCamera(null, null);
        run.Cameras.UseMyPhone(id => run.Cameras.ApplyCamera(id, Fast));
        Assert.Equal(["phone"], run.Bound);
        Assert.Equal("phone", run.Slot.BoundDeviceId);
    }

    [Fact]
    public void OtherDevice_AfterNoCamera_WithItsOwnLayer_KeepsTheWebcamOffAcrossRestart()
    {
        var run = Launch(Device("cam"), Device("card", CameraDeviceKind.CaptureCard));
        run.Service.Layouts.Apply(NamedLayoutKind.ScreenAndCamera);
        var own = run.Service.Layers.AddFromSource(SourceKind.CaptureCard);
        run.Cameras.ApplyCamera(null, null);
        run.Cameras.ApplyCamera("card", Fast);
        Assert.Equal("card", own.BoundDeviceId);
        Assert.Equal(["card"], run.Bound);
        run.Store.Dispose();

        var again = Launch(Device("cam"), Device("card", CameraDeviceKind.CaptureCard));
        Assert.Equal(["card"], again.Bound);
        var list = again.Cameras.ListDevices(null);
        Assert.Equal("card", list.Items[list.SelectedIndex].Id);

        again.Cameras.ApplyCamera("cam", Fast);
        Assert.Equal("cam", again.Slot.BoundDeviceId);
    }

    [Fact]
    public void OtherDevice_KeepsTheWebcamChosenThisSession_AndGetsItsOwnLayer()
    {
        var run = Launch(Device("cam-a"), Device("cam-b"), Device("card", CameraDeviceKind.CaptureCard));
        run.Service.Layouts.Apply(NamedLayoutKind.ScreenAndCamera);
        run.Cameras.ApplyCamera("cam-b", Fast);
        run.Cameras.ApplyCamera("card", Slow);
        Assert.Equal("cam-b", run.Slot.BoundDeviceId);
        var own = Assert.Single(run.Service.Layers.Layers, l => l.Kind == PreviewLayerKind.CaptureCardStub);
        Assert.Equal(("card", Slow.IdentityKey, true), (own.BoundDeviceId, own.BoundModeKey, own.Visible));
    }

    [Fact]
    public void OtherDevice_PickedBeforeChoosingACameraLayout_FillsTheSlot()
    {
        var run = Launch(Device("card", CameraDeviceKind.CaptureCard));
        run.Cameras.ApplyCamera("card", Fast);
        run.Service.Layouts.Apply(NamedLayoutKind.Camera);
        Assert.Equal("card", run.Slot.BoundDeviceId);
    }

    private static CameraDeviceItem Shown(Run run, CameraDeviceItem? previous = null)
    {
        var list = run.Cameras.ListDevices(previous);
        return list.Items[list.SelectedIndex];
    }

    [Theory]
    [InlineData(CameraDeviceKind.Phone)]
    [InlineData(CameraDeviceKind.CaptureCard)]
    [InlineData(CameraDeviceKind.VirtualCamera)]
    public void FreshPicker_DoesNotPreselectOtherDevices(CameraDeviceKind kind)
    {
        var run = Launch(Device("other", kind));
        var shown = Shown(run);
        Assert.Null(shown.Id);
        run.Service.Layouts.Apply(NamedLayoutKind.Camera);
        Assert.Empty(run.Bound);

        run.Devices.Add(Device("cam"));
        run.Hub.Refresh();
        Assert.Equal("cam", run.Slot.BoundDeviceId);
        Assert.Equal("cam", Shown(run, shown).Id);

        run.Cameras.ApplyCamera(null, null);
        Assert.Null(Shown(run, shown).Id);
        Assert.Null(Shown(run).Id);
    }

    [Fact]
    public void FreshPicker_PreselectsTheWebcamTheLayoutUses()
    {
        var run = Launch(Device("card", CameraDeviceKind.CaptureCard), Device("cam-a"), Device("cam-b"));
        Assert.Equal("cam-a", Shown(run).Id);
        run.Service.Layouts.Apply(NamedLayoutKind.Camera);
        CameraLayerBinder.BindListedDevice(run.Slot, Device("cam-b"));
        Assert.Equal("cam-b", Shown(run).Id);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LegacySavedOtherDevice_FillsTheSlot(bool present)
    {
        File.WriteAllText(Path.Combine(_dir, "layouts.json"),
            """{"Version":1,"Layout":"Camera","CameraId":"card","Layers":[{"Kind":"CameraStub","Rect":{"Width":1,"Height":1}}]}""");
        var card = Device("card", CameraDeviceKind.CaptureCard);
        var run = present ? Launch(card) : Launch();
        if (!present)
        {
            run.Devices.Add(card);
            run.Hub.Refresh();
        }

        Assert.Equal("card", run.Slot.BoundDeviceId);
        Assert.Equal("card", Shown(run).Id);
    }

    [Fact]
    public void RemovedPhoneLayer_DoesNotReturnInTheSlotAfterRestart()
    {
        var phone = Device("phone", CameraDeviceKind.Phone);
        var run = Launch(phone);
        run.Cameras.UseMyPhone(id => run.Cameras.ApplyCamera(id, Fast));
        run.Service.Layers.Remove(Assert.Single(run.Service.Layers.Layers).Id);
        run.Store.Dispose();

        var again = Launch(phone);
        again.Service.Layouts.Apply(NamedLayoutKind.Camera);
        Assert.Empty(again.Bound);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnpluggedChosenPhone_IsNotReplacedByAnotherPhone(bool useButton)
    {
        var chosen = Device("phone-a", CameraDeviceKind.Phone);
        var run = Launch(Device("cam"), chosen);
        run.Service.Layouts.Apply(NamedLayoutKind.ScreenAndCamera);
        run.Cameras.ApplyCamera("cam", Fast);
        if (useButton) run.Cameras.UseMyPhone(id => run.Cameras.ApplyCamera(id, Fast));
        else run.Cameras.ApplyCamera("phone-a", Slow);
        var own = Assert.Single(run.Service.Layers.Layers, l => l.Kind == PreviewLayerKind.PhoneStub);

        run.Devices.Remove("phone-a");
        run.Devices.Add(Device("phone-b", CameraDeviceKind.Phone));
        for (var i = 0; i < 2; i++)
        {
            run.Hub.Refresh();
            run.Cameras.RefreshPhoneBindings();
            Assert.False(own.IsBoundToDevice);
        }

        run.Store.Save();
        var again = Launch(Device("cam"), Device("phone-b", CameraDeviceKind.Phone));
        again.Cameras.RefreshPhoneBindings();
        Assert.Equal(["cam"], again.Bound);
        again.Store.Dispose();

        run.Devices.Add(chosen);
        run.Hub.Refresh();
        run.Cameras.RefreshPhoneBindings();
        Assert.Equal("phone-a", own.BoundDeviceId);

        run.Cameras.ApplyCamera(null, null);
        run.Cameras.RefreshPhoneBindings();
        Assert.False(own.IsBoundToDevice);
    }

    [Fact]
    public void RestoredPhone_UnpluggedMidSession_IsNotReplaced()
    {
        var chosen = Device("phone-a", CameraDeviceKind.Phone);
        var other = Device("phone-b", CameraDeviceKind.Phone);
        var run = Launch(chosen);
        run.Cameras.UseMyPhone(id => run.Cameras.ApplyCamera(id, Slow));
        run.Store.Dispose();

        var again = Launch(other, chosen);
        var own = Assert.Single(again.Service.Layers.Layers);
        Assert.Equal("phone-a", own.BoundDeviceId);
        void Refresh()
        {
            again.Hub.Refresh();
            again.Cameras.RefreshPhoneBindings();
        }

        again.Devices.Remove("phone-a");
        Refresh();
        Refresh();
        Assert.False(own.IsBoundToDevice);

        again.Devices.Add(chosen);
        Refresh();
        Assert.Equal(("phone-a", Slow.IdentityKey), (own.BoundDeviceId, own.BoundModeKey));

        again.Cameras.ApplyCamera("phone-b", Fast);
        again.Devices.Remove("phone-b");
        Refresh();
        Refresh();
        Assert.False(own.IsBoundToDevice);

        again.Cameras.ApplyCamera(null, null);
        again.Devices.Add(other);
        Refresh();
        Assert.False(own.IsBoundToDevice);
    }

    [Fact]
    public void LegacySavedOtherDevice_StaysInItsOwnLayer()
    {
        File.WriteAllText(Path.Combine(_dir, "layouts.json"),
            """{"Version":1,"Layout":"Camera","CameraId":"card","Layers":[{"Kind":"CameraStub"},{"Kind":"CaptureCardStub","DeviceId":"card"}]}""");
        var run = Launch(Device("card", CameraDeviceKind.CaptureCard));
        Assert.Equal(["card"], run.Bound);
        Assert.False(run.Slot.IsBoundToDevice);
    }

    [Theory]
    [InlineData("Elgato Facecam", CameraDeviceKind.Webcam)]
    [InlineData("Elgato Facecam MK.2", CameraDeviceKind.Webcam)]
    [InlineData("Elgato Facecam Pro", CameraDeviceKind.Webcam)]
    [InlineData("Elgato HD60 X", CameraDeviceKind.CaptureCard)]
    public void Facecam_IsAWebcam(string name, CameraDeviceKind kind) =>
        Assert.Equal(kind, CameraDeviceClassifier.Classify(name));

    [Fact]
    public void FacecamSavedAsCaptureCard_StillBinds()
    {
        var run = Launch(Device("face", CameraDeviceKind.CaptureCard, "Elgato Facecam"));
        run.Service.Layers.AddFromSource(SourceKind.CaptureCard);
        run.Cameras.ApplyCamera("face", Fast);
        run.Store.Dispose();

        var again = Launch(Device("face", CameraDeviceKind.Webcam, "Elgato Facecam"));
        Assert.Equal(["face"], again.Bound);
    }

    [Fact]
    public void UnpluggedWebcamChosenThisSession_IsNotReplaced()
    {
        var run = Launch(Device("cam-a"), Device("cam-b"));
        run.Service.Layouts.Apply(NamedLayoutKind.ScreenAndCamera);
        run.Cameras.ApplyCamera("cam-b", Fast);
        run.Devices.Remove("cam-b");
        run.Hub.Refresh();
        Assert.Empty(run.Bound);
        run.Service.Layouts.Apply(NamedLayoutKind.Camera);
        Assert.Empty(run.Bound);

        var none = run.Cameras.ListDevices(null).Items[0];
        run.Devices.Add(Device("cam-b"));
        run.Hub.Refresh();
        Assert.Equal("cam-b", run.Slot.BoundDeviceId);
        var list = run.Cameras.ListDevices(none);
        Assert.Equal("cam-b", list.Items[list.SelectedIndex].Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ChangingQuality_KeepsAHiddenCameraHidden(bool pickedFirst)
    {
        var run = Launch(Device("cam-a"), Device("cam-b"));
        run.Service.Layouts.Apply(NamedLayoutKind.ScreenAndCamera);
        if (pickedFirst) run.Cameras.ApplyCamera("cam-a", Fast);
        run.Service.Layers.SetVisible(run.Slot.Id, false);

        Assert.True(run.Cameras.ApplyCameraMode("cam-a", Slow));
        Assert.Equal(Slow.IdentityKey, run.Slot.BoundModeKey);
        Assert.False(run.Slot.Visible);

        run.Cameras.ApplyCamera("cam-b", Fast);
        Assert.True(run.Slot.Visible);
    }

    [Fact]
    public void ChoosingCamera_DoesNotWaitForLayoutsWhileHoldingTheSaveLock()
    {
        var run = Launch(Device("card", CameraDeviceKind.CaptureCard));
        run.Service.Layouts.Apply(NamedLayoutKind.Camera);
        run.Cameras.ApplyCamera("card", Fast);
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var saveGate = typeof(SavedLayouts).GetField("_gate", flags)!.GetValue(run.Store)!;
        var layoutGate = typeof(LayoutSession).GetField("_gate", flags)!.GetValue(run.Service.Layouts)!;
        var chosen = (Action)typeof(CameraLayoutController).GetField("CameraChosen", flags)!.GetValue(run.Cameras)!;

        using var started = new ManualResetEventSlim();
        var worker = new Thread(() => { started.Set(); chosen(); }) { IsBackground = true };
        var free = false;
        lock (layoutGate)
        {
            worker.Start();
            Assert.True(started.Wait(10000));
            // Give the worker time to block on the layout lock.
            Assert.False(worker.Join(500));
            free = Monitor.TryEnter(saveGate);
            if (free) Monitor.Exit(saveGate);
        }

        Assert.True(worker.Join(10000));
        Assert.True(free);
    }

    [Fact]
    public void CameraLayout_KeepsEarlierOverlaysAboveTheVerticalCamera()
    {
        var run = Launch(Device("cam"));
        var s = run.Service;
        var image = s.Layers.AddFromCatalog(PreviewLayerKind.Image);
        image.SetSolidSource(8, 8, 200, 100, 50);
        s.Vertical.SetPlacement(image.Id, new VerticalLayerPlacement { X = 0.4f, Y = 0.7f, Width = 0.2f, Height = 0.1f });

        s.Layouts.Apply(NamedLayoutKind.Camera);
        run.Slot.SetSolidSource(16, 9, 10, 20, 30);
        Assert.Equal((200, 100, 50, 255), Pixel(s, Compose(s), 0.5f, 0.75f));

        s.Layouts.Apply(NamedLayoutKind.ScreenAndCamera);
        Assert.Equal((10, 20, 30, 255), Pixel(s, Compose(s), 0.5f, 0.75f));
    }

    private static byte[] Compose(StreamService s)
    {
        s.Vertical.Enabled = true;
        var screen = new byte[32 * 18 * 4];
        Array.Fill(screen, (byte)255);
        return VerticalCanvasCompositor.Compose(screen, 32, 18, s.Layers, s.Vertical);
    }

    private static (byte B, byte G, byte R, byte A) Pixel(StreamService s, byte[] frame, float x, float y)
    {
        var i = ((int)(y * s.Vertical.Height) * s.Vertical.Width + (int)(x * s.Vertical.Width)) * 4;
        return (frame[i], frame[i + 1], frame[i + 2], frame[i + 3]);
    }

    [Fact]
    public void CameraLayout_ShowsOnlyTheCameraOnVertical_AndRestoresTheArrangement()
    {
        var run = Launch(Device("cam"));
        var s = run.Service;
        s.Layouts.Apply(NamedLayoutKind.ScreenAndCamera);
        run.Slot.SetSolidSource(16, 9, 10, 20, 30);
        s.Vertical.SetCrop(0.1f, 0f, 0.1f, 0f);
        s.Vertical.SetPlacement(run.Slot.Id, new VerticalLayerPlacement { X = 0.2f, Y = 0.6f, Width = 0.5f, Height = 0.3f });
        var before = Compose(s);
        Assert.Equal((255, 255, 255, 255), Pixel(s, before, 0.5f, 0.5f));

        s.Layouts.Apply(NamedLayoutKind.Camera);
        var frame = Compose(s);
        foreach (var (x, y) in new[] { (0.01f, 0.01f), (0.5f, 0.5f), (0.99f, 0.99f) })
            Assert.Equal((10, 20, 30, 255), Pixel(s, frame, x, y));

        s.Layers.SetVisible(run.Slot.Id, false);
        Assert.Equal((0, 0, 0, 255), Pixel(s, Compose(s), 0.5f, 0.5f));
        s.Layers.SetVisible(run.Slot.Id, true);

        s.Layouts.Apply(NamedLayoutKind.ScreenAndCamera);
        Assert.Equal(before, Compose(s));
    }

    [Fact]
    public void CameraLayout_FillsVerticalWithTheDeviceOnItsOwnLayer()
    {
        var run = Launch(Device("cam"), Device("card", CameraDeviceKind.CaptureCard));
        var s = run.Service;
        s.Layouts.Apply(NamedLayoutKind.ScreenAndCamera);
        var own = s.Layers.AddFromSource(SourceKind.CaptureCard);
        run.Cameras.ApplyCamera(null, null);
        run.Cameras.ApplyCamera("card", Fast);
        own.SetSolidSource(16, 9, 10, 20, 30);
        var before = s.Vertical.EnsurePlacement(own);

        s.Layouts.Apply(NamedLayoutKind.Camera);
        var frame = Compose(s);
        Assert.Equal((10, 20, 30, 255), Pixel(s, frame, 0.5f, 0.9f));

        s.Layouts.Apply(NamedLayoutKind.ScreenAndCamera);
        Assert.Same(before, s.Vertical.EnsurePlacement(own));
    }

    [Fact]
    public void CameraLayout_KeepsTheUsersVerticalArrangementAcrossRestart()
    {
        var run = Launch(Device("cam"));
        run.Service.Layouts.Apply(NamedLayoutKind.ScreenAndCamera);
        run.Service.Vertical.SetPlacement(run.Slot.Id, new VerticalLayerPlacement { X = 0.2f, Y = 0.6f, Width = 0.5f, Height = 0.3f });
        run.Service.Layouts.Apply(NamedLayoutKind.Camera);
        Assert.Equal(1f, run.Service.Vertical.EnsurePlacement(run.Slot).Width);
        run.Store.Dispose();

        var again = Launch(Device("cam"));
        Assert.Equal(1f, again.Service.Vertical.EnsurePlacement(again.Slot).Width);
        again.Service.Layouts.Apply(NamedLayoutKind.ScreenAndCamera);
        Assert.Equal(0.2f, again.Service.Vertical.EnsurePlacement(again.Slot).X);
    }

    [Fact]
    public void StagedCameraLayout_LeavesVerticalAloneUntilTaken()
    {
        var run = Launch(Device("cam"));
        var s = run.Service;
        s.Layouts.Apply(NamedLayoutKind.ScreenAndCamera);
        run.Slot.SetSolidSource(16, 9, 10, 20, 30);
        var before = Compose(s);
        run.Cameras.ApplyStudioMode(true, "Cut", null);
        Assert.True(run.Cameras.ChooseLayout(NamedLayoutCatalog.Get(NamedLayoutKind.Camera), true));
        Assert.Equal(before, Compose(s));

        Assert.True(s.Studio.Take(out _));
        s.Studio.ApplyTaken(() => s.Layouts.Apply(NamedLayoutKind.Camera));
        Assert.Equal((10, 20, 30, 255), Pixel(s, Compose(s), 0.5f, 0.1f));
    }
}
