using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace PulseCast.App.Capture.Wasapi;

/// <summary>
/// Enumerates WASAPI capture (microphone) and render (loopback) endpoints with explicit defaults.
/// Default policy: console-role default device for each role; if missing, first active endpoint.
/// </summary>
[SupportedOSPlatform("windows10.0.19041")]
public static class WasapiEndpointEnumerator
{
    private static readonly Guid ClsidMmDeviceEnumerator = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid IidIMmDeviceEnumerator = new("A95664D2-9614-4F35-A746-DE8DB63617E6");

    public const string DefaultMicrophoneId = "@default/mic";
    public const string DefaultLoopbackId = "@default/loopback";

    public static IReadOnlyList<AudioEndpointInfo> EnumerateMicrophones()
        => Enumerate(AudioEndpointRole.Microphone, eDataFlow.eCapture);

    public static IReadOnlyList<AudioEndpointInfo> EnumerateLoopbackRenderDevices()
        => Enumerate(AudioEndpointRole.Loopback, eDataFlow.eRender);

    /// <summary>Same list, but empty if any active device could not be read.</summary>
    internal static IReadOnlyList<AudioEndpointInfo> EnumerateAllRenderDevices()
        => Enumerate(AudioEndpointRole.Loopback, eDataFlow.eRender, requireAll: true);

    /// <summary>Null when listing failed, so a failure is not mistaken for a PC without devices.</summary>
    internal static IReadOnlyList<AudioEndpointInfo>? TryEnumerate(AudioEndpointRole role)
    {
        var list = Enumerate(role, role == AudioEndpointRole.Microphone ? eDataFlow.eCapture : eDataFlow.eRender,
            requireAll: false, out var failed);
        return failed && list.Count == 0 ? null : list;
    }

    public static AudioEndpointInfo ResolveMicrophone(string? requestedId)
        => Resolve(requestedId, EnumerateMicrophones(), DefaultMicrophoneId, "Default microphone", AudioEndpointRole.Microphone);

    public static AudioEndpointInfo ResolveLoopback(string? requestedId)
        => Resolve(requestedId, EnumerateLoopbackRenderDevices(), DefaultLoopbackId, "Default desktop audio (loopback)", AudioEndpointRole.Loopback);

    private static AudioEndpointInfo Resolve(
        string? requestedId,
        IReadOnlyList<AudioEndpointInfo> list,
        string defaultSentinel,
        string defaultName,
        AudioEndpointRole role)
    {
        if (list.Count == 0)
        {
            return new AudioEndpointInfo(defaultSentinel, defaultName + " (unavailable)", role, IsDefault: true);
        }
        if (string.IsNullOrWhiteSpace(requestedId) ||
            string.Equals(requestedId, defaultSentinel, StringComparison.OrdinalIgnoreCase))
        {
            var def = list.FirstOrDefault(e => e.IsDefault) ?? list[0];
            return def with { Id = defaultSentinel, Name = $"{defaultName} → {def.Name}", IsDefault = true };
        }

        var match = list.FirstOrDefault(e => string.Equals(e.Id, requestedId, StringComparison.OrdinalIgnoreCase));
        return match ?? (list.FirstOrDefault(e => e.IsDefault) ?? list[0]);
    }

    private static IReadOnlyList<AudioEndpointInfo> Enumerate(AudioEndpointRole role, eDataFlow flow, bool requireAll = false)
        => Enumerate(role, flow, requireAll, out _);

    private static unsafe IReadOnlyList<AudioEndpointInfo> Enumerate(
        AudioEndpointRole role, eDataFlow flow, bool requireAll, out bool failed)
    {
        failed = false;
        var results = new List<AudioEndpointInfo>();
        uint activeCount = 0;
        IMMDeviceEnumerator? enumerator = null;
        try
        {
            var type = Type.GetTypeFromCLSID(ClsidMmDeviceEnumerator)
                ?? throw new InvalidOperationException("MMDeviceEnumerator CLSID unavailable.");
            enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(type)!;

            string? defaultId = null;
            if (enumerator.GetDefaultAudioEndpoint(flow, eRole.eConsole, out var defaultDevice) == 0 && defaultDevice is not null)
            {
                try
                {
                    if (defaultDevice.GetId(out var id) == 0)
                    {
                        defaultId = id;
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(defaultDevice);
                }
            }

            // IMPORTANT: On .NET, QI for IMMDeviceCollection's IID often returns E_NOINTERFACE even
            // though EnumAudioEndpoints hands back a usable collection vtable. Do not cast the
            // out-param to a ComImport IMMDeviceCollection (InvalidCastException). Call GetCount/Item
            // through the raw IUnknown vtable instead.
            if (enumerator.EnumAudioEndpoints(flow, (int)DeviceState.Active, out var collectionPtr) != 0
                || collectionPtr == IntPtr.Zero)
            {
                failed = true;
                return results;
            }

            try
            {
                if (CollectionGetCount(collectionPtr, out var count) != 0)
                {
                    failed = true;
                    return results;
                }

                activeCount = count;
                for (uint i = 0; i < count; i++)
                {
                    if (CollectionItem(collectionPtr, i, out var devicePtr) != 0 || devicePtr == IntPtr.Zero)
                    {
                        continue;
                    }

                    IMMDevice? device = null;
                    try
                    {
                        try
                        {
                            device = (IMMDevice)Marshal.GetObjectForIUnknown(devicePtr);
                        }
                        catch (InvalidCastException ex)
                        {
                            Debug.WriteLine($"WasapiEndpointEnumerator: IMMDevice cast failed for index {i}: {ex.Message}");
                            continue;
                        }

                        if (device.GetId(out var id) != 0 || string.IsNullOrWhiteSpace(id))
                        {
                            continue;
                        }

                        var name = TryGetFriendlyName(device) ?? id;
                        var isDefault = string.Equals(id, defaultId, StringComparison.OrdinalIgnoreCase);
                        results.Add(new AudioEndpointInfo(id, name, role, isDefault));
                    }
                    finally
                    {
                        if (device is not null)
                        {
                            Marshal.ReleaseComObject(device);
                        }

                        Marshal.Release(devicePtr);
                    }
                }
            }
            finally
            {
                Marshal.Release(collectionPtr);
            }
        }
        catch (COMException)
        {
            failed = true;
            // Enumeration failed — return empty; callers treat as unavailable.
        }
        finally
        {
            if (enumerator is not null)
            {
                Marshal.ReleaseComObject(enumerator);
            }
        }

        if (results.Count != activeCount) failed = true;
        return requireAll && results.Count != activeCount ? [] : results;
    }

    /// <summary>IMMDeviceCollection::GetCount via vtable slot 3 (after IUnknown).</summary>
    private static unsafe int CollectionGetCount(IntPtr collection, out uint count)
    {
        count = 0;
        var vtable = *(IntPtr*)collection;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, uint*, int>)(*((IntPtr*)vtable + 3));
        uint local = 0;
        var hr = fn(collection, &local);
        count = local;
        return hr;
    }

    /// <summary>IMMDeviceCollection::Item via vtable slot 4 (after IUnknown).</summary>
    private static unsafe int CollectionItem(IntPtr collection, uint index, out IntPtr device)
    {
        device = IntPtr.Zero;
        var vtable = *(IntPtr*)collection;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)(*((IntPtr*)vtable + 4));
        IntPtr local = IntPtr.Zero;
        var hr = fn(collection, index, &local);
        device = local;
        return hr;
    }

    private static string? TryGetFriendlyName(IMMDevice device)
    {
        if (device.OpenPropertyStore(StorageAccess.StgmRead, out var store) != 0 || store is null)
        {
            return null;
        }

        try
        {
            var key = PropertyKey.PkeyDeviceFriendlyName;
            if (store.GetValue(ref key, out var variant) != 0)
            {
                return null;
            }

            try
            {
                if (variant.vt == (ushort)VarEnum.VT_LPWSTR && variant.union.pwszVal != IntPtr.Zero)
                {
                    return Marshal.PtrToStringUni(variant.union.pwszVal);
                }
            }
            finally
            {
                PropVariantClear(ref variant);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(store);
        }

        return null;
    }

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant pvar);

    private enum eDataFlow
    {
        eRender = 0,
        eCapture = 1,
        eAll = 2
    }

    private enum eRole
    {
        eConsole = 0,
        eMultimedia = 1,
        eCommunications = 2
    }

    [Flags]
    private enum DeviceState
    {
        Active = 0x1
    }

    private enum StorageAccess
    {
        StgmRead = 0
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey
    {
        public Guid fmtid;
        public uint pid;

        public static PropertyKey PkeyDeviceFriendlyName => new()
        {
            fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
            pid = 14
        };
    }

    [StructLayout(LayoutKind.Explicit, Size = 16)]
    private struct PropVariantUnion
    {
        [FieldOffset(0)] public IntPtr pwszVal;
        [FieldOffset(8)] public IntPtr pad;
    }

    // Native PROPVARIANT is 24 bytes on x64 (vt + reserved + 16-byte union).
    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariant
    {
        public ushort vt;
        public ushort wReserved1;
        public ushort wReserved2;
        public ushort wReserved3;
        public PropVariantUnion union;
    }

    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        // out IntPtr — do not marshal as IMMDeviceCollection (QI for that IID fails on .NET RCWs).
        [PreserveSig] int EnumAudioEndpoints(eDataFlow dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(eDataFlow dataFlow, eRole role, out IMMDevice endpoint);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr client);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr client);
    }
    [ComImport]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object interfaceToken);
        [PreserveSig] int OpenPropertyStore(StorageAccess access, out IPropertyStore properties);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out int state);
    }

    [ComImport]
    [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant pv);
        [PreserveSig] int SetValue(ref PropertyKey key, ref PropVariant pv);
        [PreserveSig] int Commit();
    }
}
