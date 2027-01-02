using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace PulseCast.App.Capture.Wasapi;

/// <summary>
/// Activates a Windows process-loopback client that captures every app's audio
/// except this process, so monitored audio played by PulseCast is not recaptured.
/// </summary>
[SupportedOSPlatform("windows10.0.19041")]
internal static class ProcessLoopback
{
    private const string DevicePath = "VAD\\Process_Loopback";
    private const int ActivationTypeProcessLoopback = 1;
    private const int ExcludeTargetProcessTree = 1;
    private const ushort VtBlob = 65;

    /// <summary>Microsoft documents process loopback from build 20348.</summary>
    public static bool IsSupported => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 20348);

    /// <summary>Returns an activated IAudioClient, or null when Windows refuses.</summary>
    public static object? TryActivateExcludingSelf(TimeSpan timeout)
    {
        if (!IsSupported)
        {
            return null;
        }

        var paramsSize = Marshal.SizeOf<ActivationParams>();
        var paramsPtr = Marshal.AllocHGlobal(paramsSize);
        var variantPtr = Marshal.AllocHGlobal(Marshal.SizeOf<BlobVariant>());
        var handler = new CompletionHandler();
        var release = true;
        try
        {
            Marshal.StructureToPtr(
                new ActivationParams
                {
                    ActivationType = ActivationTypeProcessLoopback,
                    TargetProcessId = (uint)Environment.ProcessId,
                    Mode = ExcludeTargetProcessTree
                },
                paramsPtr,
                false);
            Marshal.StructureToPtr(
                new BlobVariant { Vt = VtBlob, Size = (uint)paramsSize, Data = paramsPtr },
                variantPtr,
                false);

            var iid = new Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
            if (ActivateAudioInterfaceAsync(DevicePath, ref iid, variantPtr, handler, out var operation) != 0
                || operation is null)
            {
                return null;
            }

            try
            {
                if (!handler.Done.Wait(timeout))
                {
                    // Windows may still read these; leak 36 bytes rather than free them early.
                    release = false;
                    return null;
                }

                return operation.GetActivateResult(out var result, out var client) == 0 && result == 0
                    ? client
                    : null;
            }
            finally
            {
                Marshal.ReleaseComObject(operation);
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or EntryPointNotFoundException or DllNotFoundException)
        {
            return null;
        }
        finally
        {
            if (release)
            {
                Marshal.FreeHGlobal(variantPtr);
                Marshal.FreeHGlobal(paramsPtr);
            }
        }
    }

    [DllImport("Mmdevapi.dll", ExactSpelling = true)]
    private static extern int ActivateAudioInterfaceAsync(
        [MarshalAs(UnmanagedType.LPWStr)] string deviceInterfacePath,
        ref Guid riid,
        IntPtr activationParams,
        IActivateAudioInterfaceCompletionHandler completionHandler,
        out IActivateAudioInterfaceAsyncOperation? activationOperation);

    [StructLayout(LayoutKind.Sequential)]
    private struct ActivationParams
    {
        public int ActivationType;
        public uint TargetProcessId;
        public int Mode;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BlobVariant
    {
        public ushort Vt;
        public ushort Reserved1;
        public ushort Reserved2;
        public ushort Reserved3;
        public uint Size;
        public IntPtr Data;
    }

    [ComImport]
    [Guid("41D949AB-9862-444A-80F6-C261334DA5EB")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IActivateAudioInterfaceCompletionHandler
    {
        [PreserveSig] int ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation);
    }

    [ComImport]
    [Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IActivateAudioInterfaceAsyncOperation
    {
        [PreserveSig] int GetActivateResult(out int activateResult, [MarshalAs(UnmanagedType.IUnknown)] out object? activatedInterface);
    }

    [ComImport]
    [Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAgileObject
    {
    }

    private sealed class CompletionHandler : IActivateAudioInterfaceCompletionHandler, IAgileObject
    {
        public ManualResetEventSlim Done { get; } = new();

        public int ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation)
        {
            Done.Set();
            return 0;
        }
    }
}
