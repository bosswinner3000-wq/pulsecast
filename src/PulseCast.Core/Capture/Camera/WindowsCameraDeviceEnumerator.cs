using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace PulseCast.App.Capture.Camera;

/// <summary>
/// Enumerates video capture devices via Media Foundation, keyed by MF symbolic link.
/// Listing never opens a camera; <see cref="CameraDeviceHub"/> probes modes in the background.
/// </summary>
[SupportedOSPlatform("windows10.0.19041")]
public sealed class WindowsCameraDeviceEnumerator : ICameraDeviceEnumerator, ICameraListingStatus
{
    private static readonly Guid MfDevsourceAttributeSourceType = new("C60AC5FE-252A-478F-A0EF-BC8FA5F7CAD3");
    private static readonly Guid MfDevsourceAttributeSourceTypeVidcapGuid = new("8AC3587A-4AE7-42D8-99E0-0A6013EEF90F");
    private static readonly Guid MfDevsourceAttributeFriendlyName = new("60D0E559-52F8-4FA2-BBCE-ACDB34A8EC01");
    private static readonly Guid MfDevsourceAttributeSourceTypeVidcapSymbolicLink = new("58F0AAD8-22BF-4F8A-BB3D-D2C4978C6E2F");

    private IReadOnlyList<CameraDeviceInfo> _lastKnown = Array.Empty<CameraDeviceInfo>();
    private string _backend = "Media Foundation / Windows.Media.Capture (not probed yet).";

    public string BackendDescription => _backend;

    public bool LastListingFailed { get; private set; }

    private static readonly object EnumerateGate = new();
    private static int _mfStuck;

    public IReadOnlyList<CameraDeviceInfo> Enumerate()
    {
        if (!OperatingSystem.IsWindows())
        {
            _backend = "Camera enumeration unavailable: not Windows.";
            return Array.Empty<CameraDeviceInfo>();
        }

        // MFStartup/MFEnumDeviceSources are not safe to overlap across parallel
        // StreamService constructions on Windows CI. Enumeration itself runs on
        // a worker so hot-plug refresh does not MFStartup/MFShutdown on the UI thread.
        // Mode probing is deferred to CameraDeviceHub on a background worker.
        lock (EnumerateGate)
        {
            try
            {
                if (Volatile.Read(ref _mfStuck) != 0)
                {
                    throw new TimeoutException("Media Foundation enumeration is still blocked.");
                }

                var devices = RunBounded(EnumerateViaMediaFoundation, TimeSpan.FromSeconds(5));
                _backend = devices.Count == 0
                    ? "Media Foundation video capture devices (none connected)."
                    : "Media Foundation video capture devices.";
                _lastKnown = devices;
                LastListingFailed = false;
                return devices;
            }
            catch (Exception ex) when (ex is TypeLoadException or COMException or DllNotFoundException
                                           or EntryPointNotFoundException or InvalidCastException
                                           or TimeoutException or AggregateException)
            {
                // Keep the last Media Foundation list so IDs stay MF symbolic links.
                _backend = "Media Foundation camera enumeration is unavailable; showing the last known list.";
                LastListingFailed = true;
                return _lastKnown;
            }
        }
    }

    internal static IReadOnlyList<CameraDeviceInfo> RunBounded(
        Func<IReadOnlyList<CameraDeviceInfo>> enumerate,
        TimeSpan timeout)
    {
        var task = Task.Run(enumerate);
        if (!task.Wait(timeout))
        {
            Interlocked.Exchange(ref _mfStuck, 1);
            _ = task.ContinueWith(
                _ => Interlocked.Exchange(ref _mfStuck, 0),
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            throw new TimeoutException("Camera enumeration timed out.");
        }

        return task.GetAwaiter().GetResult();
    }

    private static IReadOnlyList<CameraDeviceInfo> EnumerateViaMediaFoundation()
    {
        MediaFoundationRuntime.AddRef();
        try
        {
            var hr = MFCreateAttributes(out var attributes, 1);
            if (hr < 0 || attributes is null)
            {
                throw new COMException("MFCreateAttributes failed.", hr);
            }

            try
            {
                hr = attributes.SetGUID(MfDevsourceAttributeSourceType, MfDevsourceAttributeSourceTypeVidcapGuid);
                if (hr < 0)
                {
                    throw new COMException("SetGUID MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE failed.", hr);
                }

                hr = MFEnumDeviceSources(attributes, out var devicesPtr, out var count);
                if (hr < 0)
                {
                    throw new COMException("MFEnumDeviceSources failed.", hr);
                }

                try
                {
                    if (devicesPtr == IntPtr.Zero || count == 0)
                    {
                        return Array.Empty<CameraDeviceInfo>();
                    }

                    var list = new List<CameraDeviceInfo>((int)count);
                    var nextUnreleased = 0;
                    try
                    {
                        for (var i = 0; i < (int)count; i++)
                        {
                            var slot = Marshal.ReadIntPtr(devicesPtr, i * IntPtr.Size);
                            nextUnreleased = i + 1;
                            if (slot == IntPtr.Zero)
                            {
                                continue;
                            }

                            IMFAttributes? source = null;
                            try
                            {
                                // MFEnumDeviceSources returns one owned reference per activate.
                                // GetObjectForIUnknown AddRefs; release the original pointer afterwards.
                                source = (IMFAttributes)Marshal.GetObjectForIUnknown(slot);
                            }
                            finally
                            {
                                Marshal.Release(slot);
                            }

                            if (source is null)
                            {
                                continue;
                            }

                            try
                            {
                                var name = ReadStringAttribute(source, MfDevsourceAttributeFriendlyName) ?? $"Camera {i + 1}";
                                var id = ReadStringAttribute(source, MfDevsourceAttributeSourceTypeVidcapSymbolicLink);
                                if (string.IsNullOrWhiteSpace(id))
                                {
                                    // Without a symbolic link the device cannot be opened.
                                    continue;
                                }

                                var kind = CameraDeviceClassifier.Classify(name);
                                var uvc = CameraDeviceClassifier.LooksUvcClassCompliant(name, kind);
                                list.Add(
                                    new CameraDeviceInfo(
                                        id,
                                        name,
                                        kind,
                                        uvc,
                                        Array.Empty<CameraCaptureMode>(),
                                        uvc ? string.Empty : CameraDeviceInfo.VendorNonUvcHonesty));
                            }
                            finally
                            {
                                Marshal.ReleaseComObject(source);
                            }
                        }
                    }
                    finally
                    {
                        ReleaseUnprocessedActivates(devicesPtr, count, nextUnreleased);
                    }

                    return list;
                }
                finally
                {
                    // Always release the activate array, including count == 0 with a non-null pointer.
                    if (devicesPtr != IntPtr.Zero)
                    {
                        Marshal.FreeCoTaskMem(devicesPtr);
                    }
                }
            }
            finally
            {
                Marshal.ReleaseComObject(attributes);
            }
        }
        finally
        {
            MediaFoundationRuntime.Release();
        }
    }

    private static void ReleaseUnprocessedActivates(IntPtr devicesPtr, uint count, int nextUnreleased)
    {
        if (devicesPtr == IntPtr.Zero)
        {
            return;
        }

        for (var i = nextUnreleased; i < (int)count; i++)
        {
            var slot = Marshal.ReadIntPtr(devicesPtr, i * IntPtr.Size);
            if (slot != IntPtr.Zero)
            {
                Marshal.Release(slot);
            }
        }
    }

    private static string? ReadStringAttribute(IMFAttributes attributes, Guid key)
    {
        if (attributes.GetAllocatedString(key, out var ptr, out _) < 0 || ptr == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStringUni(ptr);
        }
        finally
        {
            Marshal.FreeCoTaskMem(ptr);
        }
    }

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFCreateAttributes(out IMFAttributes ppMFAttributes, uint cInitialSize);

    [DllImport("mf.dll", ExactSpelling = true)]
    private static extern int MFEnumDeviceSources(
        IMFAttributes pAttributes,
        out IntPtr pppSourceActivate,
        out uint pcSourceActivate);

    [ComImport]
    [Guid("2CD2D921-C447-44A7-A13C-4ADABFC247E3")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMFAttributes
    {
        void GetItem();
        void GetItemType();
        void CompareItem();
        void Compare();
        [PreserveSig] int GetUINT32(in Guid guidKey, out uint punValue);
        [PreserveSig] int GetUINT64(in Guid guidKey, out ulong punValue);
        void GetDouble();
        [PreserveSig] int GetGUID(in Guid guidKey, out Guid pguidValue);
        void GetStringLength();
        void GetString();
        [PreserveSig] int GetAllocatedString(in Guid guidKey, out IntPtr ppwszValue, out uint pcchLength);
        void GetBlobSize();
        void GetBlob();
        void GetAllocatedBlob();
        void GetUnknown();
        void SetItem();
        void DeleteItem();
        void DeleteAllItems();
        [PreserveSig] int SetUINT32(in Guid guidKey, uint unValue);
        [PreserveSig] int SetUINT64(in Guid guidKey, ulong unValue);
        void SetDouble();
        [PreserveSig] int SetGUID(in Guid guidKey, in Guid guidValue);
        [PreserveSig] int SetString(in Guid guidKey, [In, MarshalAs(UnmanagedType.LPWStr)] string wszValue);
        void SetBlob();
        [PreserveSig] int SetUnknown(in Guid guidKey, [MarshalAs(UnmanagedType.IUnknown)] object pUnknown);
        void LockStore();
        void UnlockStore();
        void GetCount();
        void GetItemByIndex();
        void CopyAllItems();
    }
}
