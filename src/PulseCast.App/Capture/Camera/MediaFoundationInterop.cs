using System.Runtime.InteropServices;

namespace PulseCast.App.Capture.Camera;

internal static class MediaFoundationInterop
{
    public const uint FirstVideoStream = 0xFFFFFFFC;
    public const uint AllStreams = 0xFFFFFFFE;
    public const uint EndOfStream = 0x00000002;
    public const uint CurrentMediaTypeChanged = 0x00000020;
    public const int NoMoreTypes = unchecked((int)0xC00D36B9); // MF_E_NO_MORE_TYPES

    public static readonly Guid SourceType = new("C60AC5FE-252A-478F-A0EF-BC8FA5F7CAD3");
    public static readonly Guid SourceTypeVideoCapture = new("8AC3587A-4AE7-42D8-99E0-0A6013EEF90F");
    public static readonly Guid VideoCaptureSymbolicLink = new("58F0AAD8-22BF-4F8A-BB3D-D2C4978C6E2F");
    public static readonly Guid EnableVideoProcessing = new("FB394F3D-CCF1-42EE-BBB3-F9B845D5681D");
    public static readonly Guid AsyncCallback = new("1E3DBEAC-BB43-4C35-B507-CD644464C965");
    public static readonly Guid MajorType = new("48EBA18E-F8C9-4687-BF11-0A74C9F96A8F");
    public static readonly Guid MediaTypeVideo = new("73646976-0000-0010-8000-00AA00389B71");
    public static readonly Guid Subtype = new("F7E34C9A-42E8-4714-B74B-CB29D72C35E5");
    public static readonly Guid VideoFormatRgb32 = new("00000016-0000-0010-8000-00AA00389B71");
    public static readonly Guid FrameSize = new("1652C33D-D6B2-4012-B834-72030849A37D");
    public static readonly Guid FrameRate = new("C459A2E8-3D2C-4E44-B132-FEE5156C7BB0");
    public static readonly Guid DefaultStride = new("644B4E48-1E02-4516-B0EB-C01CA9D49AC6");

    public static void Check(int hresult)
    {
        if (hresult < 0)
        {
            throw new COMException("Media Foundation camera operation failed.", hresult);
        }
    }

    public static ulong PackRatio(uint numerator, uint denominator) =>
        ((ulong)numerator << 32) | denominator;

    public static (uint Numerator, uint Denominator) UnpackRatio(ulong value) =>
        ((uint)(value >> 32), (uint)value);

    public static void Release<T>(ref T? comObject) where T : class
    {
        if (comObject is not null && Marshal.IsComObject(comObject))
        {
            Marshal.ReleaseComObject(comObject);
        }

        comObject = null;
    }

    [DllImport("mfplat.dll", ExactSpelling = true)]
    public static extern int MFStartup(uint version, uint flags);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    public static extern int MFShutdown();

    [DllImport("mfplat.dll", ExactSpelling = true)]
    public static extern int MFCreateAttributes(out WindowsCameraDeviceEnumerator.IMFAttributes attributes, uint initialSize);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    public static extern int MFCreateMediaType(out IMFMediaType mediaType);

    [DllImport("mf.dll", ExactSpelling = true)]
    public static extern int MFCreateDeviceSource(
        WindowsCameraDeviceEnumerator.IMFAttributes attributes,
        out IMFMediaSource mediaSource);

    [DllImport("mfreadwrite.dll", ExactSpelling = true)]
    public static extern int MFCreateSourceReaderFromMediaSource(
        IMFMediaSource mediaSource,
        WindowsCameraDeviceEnumerator.IMFAttributes? attributes,
        out IMFSourceReader sourceReader);
}

internal static class MediaFoundationRuntime
{
    private static readonly MediaFoundationRefCount Shared = new(
        () => MediaFoundationInterop.MFStartup(0x00020070, 0),
        () => MediaFoundationInterop.MFShutdown());

    public static void AddRef() => Shared.AddRef();

    public static void Release() => Shared.Release();
}

/// <summary>Pairs one MFStartup with one MFShutdown across overlapping users.</summary>
internal sealed class MediaFoundationRefCount
{
    private readonly object _gate = new();
    private readonly Func<int> _startup;
    private readonly Func<int> _shutdown;
    private int _count;

    public MediaFoundationRefCount(Func<int> startup, Func<int> shutdown)
    {
        _startup = startup;
        _shutdown = shutdown;
    }

    public void AddRef()
    {
        lock (_gate)
        {
            if (_count == 0)
            {
                MediaFoundationInterop.Check(_startup());
            }

            _count++;
        }
    }

    public void Release()
    {
        lock (_gate)
        {
            if (_count == 0)
            {
                return;
            }

            _count--;
            if (_count == 0)
            {
                try { _shutdown(); } catch { /* Shutdown is best-effort. */ }
            }
        }
    }
}

[ComImport]
[Guid("279A808D-AEC7-40C8-9C6B-A6B492C78A66")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMFMediaSource
{
    void GetEvent();
    void BeginGetEvent();
    void EndGetEvent();
    void QueueEvent();
    void GetCharacteristics();
    void CreatePresentationDescriptor();
    void Start();
    void Stop();
    void Pause();
    [PreserveSig] int Shutdown();
}

[ComImport]
[Guid("44AE0FA8-EA31-4109-8D2E-4CAE4997C555")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMFMediaType
{
    void GetItem();
    void GetItemType();
    void CompareItem();
    void Compare();
    [PreserveSig] int GetUINT32(in Guid key, out uint value);
    [PreserveSig] int GetUINT64(in Guid key, out ulong value);
    void GetDouble();
    [PreserveSig] int GetGUID(in Guid key, out Guid value);
    void GetStringLength();
    void GetString();
    void GetAllocatedString();
    void GetBlobSize();
    void GetBlob();
    void GetAllocatedBlob();
    void GetUnknown();
    void SetItem();
    void DeleteItem();
    void DeleteAllItems();
    [PreserveSig] int SetUINT32(in Guid key, uint value);
    [PreserveSig] int SetUINT64(in Guid key, ulong value);
    void SetDouble();
    [PreserveSig] int SetGUID(in Guid key, in Guid value);
    void SetString();
    void SetBlob();
    void SetUnknown();
    void LockStore();
    void UnlockStore();
    void GetCount();
    void GetItemByIndex();
    void CopyAllItems();
    [PreserveSig] int GetMajorType(out Guid majorType);
    void IsCompressedFormat();
    void IsEqual();
    void GetRepresentation();
    void FreeRepresentation();
}

[ComImport]
[Guid("70AE66F2-C809-4E4F-8915-BDCB406B7993")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMFSourceReader
{
    void GetStreamSelection();
    [PreserveSig] int SetStreamSelection(uint streamIndex, [MarshalAs(UnmanagedType.Bool)] bool selected);
    [PreserveSig] int GetNativeMediaType(uint streamIndex, uint typeIndex, out IMFMediaType mediaType);
    [PreserveSig] int GetCurrentMediaType(uint streamIndex, out IMFMediaType mediaType);
    [PreserveSig] int SetCurrentMediaType(uint streamIndex, IntPtr reserved, IMFMediaType mediaType);
    void SetCurrentPosition();
    [PreserveSig] int ReadSample(
        uint streamIndex,
        uint controlFlags,
        IntPtr actualStreamIndex,
        IntPtr streamFlags,
        IntPtr timestamp,
        IntPtr sample);
    [PreserveSig] int Flush(uint streamIndex);
    void GetServiceForStream();
    void GetPresentationAttribute();
}

[ComImport]
[Guid("DEEC8D99-FA1D-4D82-84C2-2C8969944867")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMFSourceReaderCallback
{
    [PreserveSig] int OnReadSample(
        int status,
        uint streamIndex,
        uint streamFlags,
        long timestamp,
        IntPtr sample);
    [PreserveSig] int OnFlush(uint streamIndex);
    [PreserveSig] int OnEvent(uint streamIndex, IntPtr mediaEvent);
}

[ComImport]
[Guid("C40A00F2-B93A-4D80-AE8C-5A1C634F58E4")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMFSample
{
    void GetItem();
    void GetItemType();
    void CompareItem();
    void Compare();
    [PreserveSig] int GetUINT32(in Guid key, out uint value);
    [PreserveSig] int GetUINT64(in Guid key, out ulong value);
    void GetDouble();
    [PreserveSig] int GetGUID(in Guid key, out Guid value);
    void GetStringLength();
    void GetString();
    void GetAllocatedString();
    void GetBlobSize();
    void GetBlob();
    void GetAllocatedBlob();
    void GetUnknown();
    void SetItem();
    void DeleteItem();
    void DeleteAllItems();
    [PreserveSig] int SetUINT32(in Guid key, uint value);
    [PreserveSig] int SetUINT64(in Guid key, ulong value);
    void SetDouble();
    [PreserveSig] int SetGUID(in Guid key, in Guid value);
    void SetString();
    void SetBlob();
    void SetUnknown();
    void LockStore();
    void UnlockStore();
    void GetCount();
    void GetItemByIndex();
    void CopyAllItems();
    void GetSampleFlags();
    void SetSampleFlags();
    void GetSampleTime();
    void SetSampleTime();
    void GetSampleDuration();
    void SetSampleDuration();
    void GetBufferCount();
    void GetBufferByIndex();
    [PreserveSig] int ConvertToContiguousBuffer(out IMFMediaBuffer buffer);
    void AddBuffer();
    void RemoveBufferByIndex();
    void RemoveAllBuffers();
    void GetTotalLength();
    void CopyToBuffer();
}

[ComImport]
[Guid("045FA593-8799-42B8-BC8D-8968C6453507")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMFMediaBuffer
{
    [PreserveSig] int Lock(out IntPtr buffer, out uint maxLength, out uint currentLength);
    [PreserveSig] int Unlock();
    void GetCurrentLength();
    void SetCurrentLength();
    void GetMaxLength();
}
