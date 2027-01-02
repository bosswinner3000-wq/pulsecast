using PulseCast.App.Capture;
using PulseCast.App.Capture.Camera;
using PulseCast.App.Capture.Phone;

namespace PulseCast.App.Services;

internal sealed record CameraDeviceItem(string? Id, string Label)
{
    /// <summary>Shown while the first listing runs, so it is not a choice of (none).</summary>
    internal bool AwaitingDevices { get; init; }

    /// <summary>Shown because no webcam is listed yet, so it is not a choice of (none).</summary>
    internal bool NoWebcamYet { get; init; }

    public override string ToString() => Label;
}

internal sealed record CameraModeItem(CameraCaptureMode? Mode, string Label)
{
    public override string ToString() => Label;
}

internal sealed record PickerChoices<T>(IReadOnlyList<T> Items, int SelectedIndex);

internal sealed record PhoneUseView(string PairingText, string Activity);

/// <summary>
/// Camera picking, phone selection, layout choice, and studio staging for one session,
/// independent of any UI toolkit.
/// </summary>
internal sealed class CameraLayoutController
{
    internal const string LayoutLookPrefix = "layout:";

    private readonly StreamService _service;
    private bool _phoneLayersExplicitlyUnbound;
    private bool _bindBrowserPhone;
    private string? _chosenCameraId;
    private bool _awaitingChosenCamera;
    private bool _usingPhoneOnScreen;
    // The phone picked for its own layer this session. It is waited for while unplugged.
    private volatile string? _heldPhoneId;

    public CameraLayoutController(StreamService service) => _service = service;

    /// <summary>The camera the user picked, kept while a restored one is missing.</summary>
    internal string? ChosenCameraId => _chosenCameraId;

    internal bool PhoneLayersExplicitlyUnbound => _phoneLayersExplicitlyUnbound;

    /// <summary>Raised after the user changes the camera choice.</summary>
    internal event Action? CameraChosen;

    /// <summary>A phone was bound without necessarily becoming <see cref="ChosenCameraId"/>.</summary>
    internal event Action<CameraDeviceInfo>? PhoneChosen;

    internal void RestoreCameraChoice(string? deviceId, bool phoneUnbound, string? heldPhoneId = null)
    {
        _heldPhoneId = heldPhoneId;
        _chosenCameraId = deviceId;
        _awaitingChosenCamera = deviceId is not null;
        _phoneLayersExplicitlyUnbound = phoneUnbound;
    }

    public string LayoutNote => _service.Layouts.HonestyNote;
    public string StudioPreviewText => "Studio Preview: " + (_service.Studio.PreviewLook ?? "—");
    public string StudioProgramText => "Studio Program: " + (_service.Studio.ProgramLook ?? "—");

    public static string VerticalNote(bool on) =>
        on ? VerticalCanvas.DualDestinationHonesty + " " + VerticalCanvas.RecordingHonesty : string.Empty;

    /// <summary>Applies a layout, or stages it in studio mode. Returns true when staged.</summary>
    public bool ChooseLayout(NamedLayoutCatalog.Entry entry, bool studioModeOn)
    {
        if (studioModeOn)
        {
            _service.Studio.StagePreview(LayoutLookPrefix + entry.DisplayName);
            return true;
        }

        _service.Layouts.Apply(entry.Kind);
        return false;
    }

    public void ApplyStudioMode(bool on, string? transition, NamedLayoutCatalog.Entry? selected)
    {
        if (!on)
        {
            _service.Studio.Disable();
            return;
        }

        _service.Studio.Enable();
        _service.Studio.Transition = StudioMode.ParseTransition(transition);
        if (selected is not null)
        {
            _service.Studio.StagePreview(LayoutLookPrefix + selected.DisplayName);
        }
    }

    /// <summary>Lists devices after a (none) entry and keeps the previous choice when possible.</summary>
    public PickerChoices<CameraDeviceItem> ListDevices(CameraDeviceItem? previous)
    {
        // Read the flag first: the hub publishes devices before clearing it.
        var listing = _service.Cameras.IsListing;
        var devices = _service.Cameras.Devices;
        var none = listing && devices.Count == 0
            ? new CameraDeviceItem(null, "(looking for cameras…)") { AwaitingDevices = true }
            : new CameraDeviceItem(null, "(none — plug in a UVC device)");
        var items = new List<CameraDeviceItem> { none };
        var deviceIds = new List<string>();
        foreach (var device in devices)
        {
            var suffix = device.Kind switch
            {
                CameraDeviceKind.Phone => " · phone",
                CameraDeviceKind.CaptureCard => " · capture card",
                CameraDeviceKind.VirtualCamera => " · virtual",
                _ => string.Empty
            };
            items.Add(new CameraDeviceItem(device.Id, device.PlainName + suffix));
            deviceIds.Add(device.Id);
        }

        var previousId = previous?.Id;
        var previousNone = previous is { AwaitingDevices: false } && string.IsNullOrEmpty(previousId);
        var unchosen = _chosenCameraId is null && !_service.Layouts.CameraExplicitlyUnbound;
        if (previous is null or { AwaitingDevices: true } or { NoWebcamYet: true } || (_awaitingChosenCamera && previousNone))
        {
            previousId = _chosenCameraId;
            previousNone = _service.Layouts.CameraExplicitlyUnbound && _chosenCameraId is null;
            if (unchosen)
            {
                // Show what the layout binds. Other device kinds bind only when picked.
                previousId = _service.Layers.Layers.FirstOrDefault(l => l.Kind == PreviewLayerKind.CameraStub)?.BoundDeviceId;
                if (previousId is null || !deviceIds.Contains(previousId))
                {
                    previousId = devices.FirstOrDefault(d => d.Kind == CameraDeviceKind.Webcam)?.Id;
                }

                previousNone = previousId is null;
                if (previousNone) items[0] = none with { NoWebcamYet = true };
            }
        }

        var index = CameraPickerSelection.DeviceIndexAfterRefresh(previousNone, previousId, deviceIds);
        if (index == 0 && _bindBrowserPhone && !_phoneLayersExplicitlyUnbound)
        {
            // Show the phone that is about to bind, so choosing (none) can unbind it.
            index = deviceIds.IndexOf(PhoneCameraFeed.DeviceId) + 1;
        }

        return new PickerChoices<CameraDeviceItem>(items, index);
    }

    public PickerChoices<CameraModeItem> ListModes(string? deviceId)
    {
        var device = Find(deviceId);
        if (device is null || device.Modes.Count == 0)
        {
            return new PickerChoices<CameraModeItem>(new[] { new CameraModeItem(null, "(no modes reported yet)") }, 0);
        }

        var remembered = _service.Layouts.ResolvePreferredMode(device)?.IdentityKey;
        var labels = CameraModeLabels.Build(device.Modes);
        return new PickerChoices<CameraModeItem>(
            device.Modes.Select((mode, i) => new CameraModeItem(mode, labels[i])).ToArray(),
            CameraPickerSelection.ModeIndexAfterRefresh(device.Modes, remembered));
    }

    /// <summary>
    /// Changes the quality of a device without changing which device is chosen or which
    /// layers are shown. Returns true when the current layout was reapplied.
    /// </summary>
    public bool ApplyCameraMode(string? deviceId, CameraCaptureMode mode)
    {
        if (Find(deviceId) is not { } device) return false;
        _service.Layouts.RememberCameraMode(device.Id, mode.IdentityKey);
        foreach (var layer in _service.Layers.Layers.Where(l => l.BoundDeviceId == device.Id))
        {
            CameraLayerBinder.BindListedDevice(layer, device, mode);
        }

        var reapplied = _service.Layouts.Current is NamedLayoutKind.ScreenAndCamera or NamedLayoutKind.Camera;
        if (reapplied) _service.Layouts.ReapplyKeepingCameraState();
        _service.Layers.NotifyMutated();
        return reapplied;
    }

    /// <summary>Binds the picked camera. Returns true when the current layout was reapplied.</summary>
    public bool ApplyCamera(string? deviceId, CameraCaptureMode? mode)
    {
        var device = Find(deviceId);
        var layouts = _service.Layouts;
        var reapplied = layouts.Current is NamedLayoutKind.ScreenAndCamera or NamedLayoutKind.Camera;
        _chosenCameraId = device?.Id;
        _awaitingChosenCamera = device is not null;
        PreviewLayer? ownLayer = null;
        if (device is null)
        {
            layouts.CameraExplicitlyUnbound = true;
            layouts.PreferredWebcamId = null;
            _phoneLayersExplicitlyUnbound = true;
            _heldPhoneId = null;
        }
        else if (device.Kind == CameraDeviceKind.Webcam)
        {
            layouts.HoldChosenCamera(device.Id);
        }
        else
        {
            if (device.Kind == CameraDeviceKind.Phone)
            {
                _phoneLayersExplicitlyUnbound = false;
            }

            // A phone or card never turns a webcam on or replaces a chosen one.
            var ownKind = LayerKindFor(device.Kind);
            ownLayer = _service.Layers.Layers.FirstOrDefault(l => l.Kind == ownKind);
            var holdsSlot = layouts.HoldsChosenCamera && layouts.PreferredWebcamId == device.Id;
            if (!holdsSlot && (ownLayer is not null || _usingPhoneOnScreen
                || (layouts.HoldsChosenCamera && !layouts.OtherDeviceInSlot)))
            {
                if (ownLayer is null && reapplied)
                {
                    ownLayer = _service.Layers.AddFromCatalog(ownKind);
                }
            }
            else
            {
                layouts.HoldChosenCamera(device.Id, otherDevice: true);
                ownLayer = null;
            }
        }

        if (device is not null && mode is not null)
        {
            _service.Layouts.RememberCameraMode(device.Id, mode.IdentityKey);
        }

        if (device?.Kind == CameraDeviceKind.Phone) _heldPhoneId = ownLayer is null ? null : device.Id;
        CameraLayerBinder.ApplyPickerSelection(_service.Layers, device, mode);

        if (reapplied)
        {
            if (ownLayer is not null) layouts.ReapplyKeepingCameraState();
            else layouts.Apply(layouts.Current);
            if (ownLayer is not null)
            {
                _service.Layers.SetVisible(ownLayer.Id, true);
                _service.Layers.Select(ownLayer.Id);
            }
            // Re-apply preferred device/mode after layout bind.
            if (device is not null)
            {
                if (device?.Kind == CameraDeviceKind.Phone) _heldPhoneId = ownLayer is null ? null : device.Id;
        CameraLayerBinder.ApplyPickerSelection(_service.Layers, device, mode);
            }
        }

        _service.Layers.NotifyMutated();
        CameraChosen?.Invoke();
        return reapplied;
    }

    public string DescribeCamera(string? deviceId, CameraCaptureMode? mode)
    {
        var device = Find(deviceId);
        if (device is null)
        {
            return _service.Cameras.BackendDescription
                + " Plug in a UVC webcam, phone, or capture card — it appears by plain name. "
                + CameraDeviceInfo.VendorNonUvcHonesty;
        }

        var vendor = device.IsUvcClassCompliant
            ? string.Empty
            : " " + (string.IsNullOrWhiteSpace(device.VendorHonestyNote)
                ? CameraDeviceInfo.VendorNonUvcHonesty
                : device.VendorHonestyNote);
        var live = _service.Layers.Layers.Any(layer =>
            string.Equals(layer.BoundDeviceId, device.Id, StringComparison.Ordinal)
            && layer.HasLiveCapture);
        if (!live || device.Modes.Count == 0 || mode is null)
        {
            return $"{device.PlainName} — listed by plain name; {PreviewLayer.PreviewCaptureInactiveHonesty} (placeholder).{vendor}";
        }

        return $"{device.PlainName} — {mode.DisplayLabel}.{vendor}";
    }

    /// <summary>
    /// Uses a listed phone. <paramref name="selectDevice"/> must pick it in the host's list,
    /// applying it through <see cref="ApplyCamera"/> when the choice changes.
    /// </summary>
    public PhoneUseView UseMyPhone(Action<string> selectDevice)
    {
        var browser = _service.PhoneCamera;
        if (browser.IsRunning)
        {
            if (!browser.NeedsNewCode)
            {
                browser.Stop();
                _bindBrowserPhone = false;
                return new PhoneUseView(DescribePhone(), "Phone camera connection stopped.");
            }

            return StartBrowserPhone();
        }

        var result = PhoneUseMyPhoneFlow.Resolve(_service.Cameras, pairing: null);
        if (result.Outcome != PhoneUseMyPhoneOutcome.SelectedExistingDevice || result.Device is null)
        {
            return StartBrowserPhone();
        }

        var device = result.Device;
        _phoneLayersExplicitlyUnbound = false;
        // In the Screen layout the phone needs its own layer to appear now.
        _usingPhoneOnScreen = _service.Layouts.Current == NamedLayoutKind.Screen;
        try { selectDevice(device.Id); }
        finally { _usingPhoneOnScreen = false; }
        EnsurePhoneLayerBound(device);
        PhoneChosen?.Invoke(device);
        var live = _service.Layers.Layers.Any(layer =>
            string.Equals(layer.BoundDeviceId, device.Id, StringComparison.Ordinal)
            && layer.HasLiveCapture);
        return live
            ? new PhoneUseView(
                $"{device.PlainName} selected — USB webcam or Windows connected camera. "
                + "PulseCast Remote is a separate opt-in control page.",
                $"Use my phone — {device.PlainName}.")
            : new PhoneUseView(
                $"{device.PlainName} selected — listed by plain name; "
                + $"{PreviewLayer.PreviewCaptureInactiveHonesty} (placeholder). "
                + "PulseCast Remote is a separate opt-in control page.",
                $"Use my phone — {device.PlainName} (placeholder; {PreviewLayer.PreviewCaptureInactiveHonesty}).");
    }

    public string PhoneButtonText =>
        _service.PhoneCamera.IsRunning && !_service.PhoneCamera.NeedsNewCode
            ? PhoneCameraHost.StopLabel
            : "Use my phone";

    /// <summary>Identifies the QR code to show now, or null. Contains the pairing code.</summary>
    public string? PhoneQrKey => _service.PhoneCamera.QrPayload;

    public byte[]? CreatePhoneQrPng() => _service.PhoneCamera.CreateQrPng();

    private PhoneUseView StartBrowserPhone()
    {
        var error = _service.PhoneCamera.Start();
        if (error is not null)
        {
            return new PhoneUseView(error + " " + SourceCatalog.PhoneBrowserPairingOffHonesty, error);
        }

        _bindBrowserPhone = true;
        _phoneLayersExplicitlyUnbound = false;
        return new PhoneUseView(_service.PhoneCamera.Describe(), "Waiting for your phone to connect over Wi-Fi.");
    }

    public void RefreshPhoneBindings()
    {
        if (_bindBrowserPhone && Find(PhoneCameraFeed.DeviceId) is { } browser)
        {
            _bindBrowserPhone = false;
            if (!_phoneLayersExplicitlyUnbound)
            {
                EnsurePhoneLayerBound(browser);
                PhoneChosen?.Invoke(browser);
            }
        }

        var held = _heldPhoneId;
        PhoneLayerBinding.Refresh(_service.Layers, _service.Cameras, _phoneLayersExplicitlyUnbound || held is not null, IsAwaitingSavedDevice);
        if (held is not null && Find(held) is { Kind: CameraDeviceKind.Phone } phone)
        {
            foreach (var layer in _service.Layers.Layers)
            {
                if (layer.Kind == PreviewLayerKind.PhoneStub && !layer.IsBoundToDevice && IsAwaitingSavedDevice?.Invoke(layer.Id) != true)
                {
                    CameraLayerBinder.BindListedDevice(layer, phone, _service.Layouts.ResolvePreferredMode(phone));
                    _service.Layers.NotifyMutated();
                }
            }
        }
    }

    /// <summary>The chosen phone an unbound phone layer is waiting for, or null.</summary>
    internal string? AwaitedPhone(PreviewLayer layer) =>
        layer.Kind == PreviewLayerKind.PhoneStub && !layer.IsBoundToDevice ? _heldPhoneId : null;

    internal Func<string, bool>? IsAwaitingSavedDevice { get; set; }

    public string DescribePhone()
    {
        if (_service.PhoneCamera.IsRunning)
        {
            return _service.PhoneCamera.Describe();
        }

        var phoneLayer = FindPhoneLayer();
        if (phoneLayer is { IsBoundToDevice: true })
        {
            return phoneLayer.HasLiveCapture
                ? phoneLayer.HonestyNote
                : $"{phoneLayer.DisplayName} — listed by plain name; {PreviewLayer.PreviewCaptureInactiveHonesty} (placeholder).";
        }

        return SourceCatalog.PhoneWaitingHonesty;
    }

    private CameraDeviceInfo? Find(string? deviceId) =>
        string.IsNullOrEmpty(deviceId) ? null : _service.Cameras.FindById(deviceId);

    private PreviewLayer? FindPhoneLayer() =>
        _service.Layers.Layers.FirstOrDefault(l => l.Kind == PreviewLayerKind.PhoneStub)
        ?? _service.Layers.Layers.FirstOrDefault(l =>
            l.Kind == PreviewLayerKind.CameraStub && Find(l.BoundDeviceId)?.Kind == CameraDeviceKind.Phone);

    private static PreviewLayerKind LayerKindFor(CameraDeviceKind kind) => kind switch
    {
        CameraDeviceKind.Phone => PreviewLayerKind.PhoneStub,
        CameraDeviceKind.CaptureCard => PreviewLayerKind.CaptureCardStub,
        CameraDeviceKind.VirtualCamera => PreviewLayerKind.VirtualCameraStub,
        _ => PreviewLayerKind.CameraStub
    };

    private void EnsurePhoneLayerBound(CameraDeviceInfo device)
    {
        var layouts = _service.Layouts;
        // The phone already fills the camera slot, so a second layer would repeat it.
        var layer = layouts.OtherDeviceInSlot && layouts.PreferredWebcamId == device.Id
            ? _service.Layers.Layers.FirstOrDefault(l => l.Kind == PreviewLayerKind.CameraStub)
            : null;
        if (layer is not null)
        {
            CameraLayerBinder.BindListedDevice(layer, device, layouts.ResolvePreferredMode(device));
        }
        else
        {
            _heldPhoneId = device.Id;
            layer = _service.Layers.Layers.FirstOrDefault(l => l.Kind == PreviewLayerKind.PhoneStub)
                ?? _service.Layers.AddFromSource(SourceKind.YourPhone);
            CameraLayerBinder.BindListedDevice(
                layer,
                device,
                device.Modes.Count == 0 ? null : CameraCaptureMode.AutoPick(device.Modes));
        }

        _service.Layers.SetVisible(layer.Id, true);
        _service.Layers.Select(layer.Id);
        _service.Layers.NotifyMutated();
    }
}
