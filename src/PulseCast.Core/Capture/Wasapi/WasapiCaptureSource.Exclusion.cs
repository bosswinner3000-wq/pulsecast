using System.Runtime.InteropServices;

namespace PulseCast.App.Capture.Wasapi;

public sealed partial class WasapiCaptureSource : ISelfExcludingLoopback
{
    private const int EventCallback = 0x00040000;
    private static readonly TimeSpan ExclusionTimeout = TimeSpan.FromSeconds(1);

    private int _excludeRequested;
    private int _excludeState; // 0 = normal, 1 = excluding, -1 = unavailable

    bool ISelfExcludingLoopback.IsExcludingSelf => Volatile.Read(ref _excludeState) == 1;

    bool ISelfExcludingLoopback.SetExcludeSelf(bool exclude, CancellationToken token)
    {
        if (!_loopback || !ProcessLoopback.IsSupported)
        {
            return false;
        }

        if (exclude)
        {
            Interlocked.CompareExchange(ref _excludeState, 0, -1);
        }

        Volatile.Write(ref _excludeRequested, exclude ? 1 : 0);
        if (!exclude)
        {
            return false;
        }

        var deadline = Environment.TickCount64 + (long)(ExclusionTimeout.TotalMilliseconds * 1.5);
        while (Environment.TickCount64 < deadline && !IsLost)
        {
            var state = Volatile.Read(ref _excludeState);
            if (state != 0)
            {
                return state == 1;
            }

            if (token.WaitHandle.WaitOne(10))
            {
                break;
            }
        }

        return false;
    }

    /// <summary>Side capture used on the pump thread while monitoring shares this device.</summary>
    private sealed class ExcludingCapture : IDisposable
    {
        private readonly IAudioClient _client;
        private readonly IAudioCaptureClient _capture;
        private readonly EventWaitHandle _ready;

        private ExcludingCapture(IAudioClient client, IAudioCaptureClient capture, EventWaitHandle ready)
        {
            _client = client;
            _capture = capture;
            _ready = ready;
        }

        public static ExcludingCapture? TryOpen()
        {
            object? activated = ProcessLoopback.TryActivateExcludingSelf(ExclusionTimeout);
            if (activated is null)
            {
                return null;
            }

            IAudioCaptureClient? capture = null;
            var ready = new EventWaitHandle(false, EventResetMode.AutoReset);
            var ptr = Marshal.AllocHGlobal(Marshal.SizeOf<WaveFormatEx>());
            try
            {
                if (activated is not IAudioClient client)
                {
                    return null;
                }

                Marshal.StructureToPtr(
                    new WaveFormatEx
                    {
                        FormatTag = 1,
                        Channels = 2,
                        SamplesPerSec = AudioFormatConverter.TargetSampleRate,
                        AvgBytesPerSec = AudioFormatConverter.TargetSampleRate * 4,
                        BlockAlign = 4,
                        BitsPerSample = 16
                    },
                    ptr,
                    false);
                var flags = AudClntStreamFlags.Loopback | (AudClntStreamFlags)(EventCallback | AutoConvertPcm);
                if (client.Initialize(AudClntShareMode.Shared, flags, 2_000_000, 0, ptr, IntPtr.Zero) != 0
                    || client.SetEventHandle(ready.SafeWaitHandle.DangerousGetHandle()) != 0)
                {
                    return null;
                }

                var iid = IidIAudioCaptureClient;
                if (client.GetService(ref iid, out var obj) != 0 || obj is not IAudioCaptureClient opened)
                {
                    return null;
                }

                capture = opened;
                if (client.Start() != 0)
                {
                    return null;
                }

                var result = new ExcludingCapture(client, capture, ready);
                activated = null;
                return result;
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException)
            {
                return null;
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
                if (activated is not null)
                {
                    if (capture is not null) Marshal.ReleaseComObject(capture);
                    Marshal.ReleaseComObject(activated);
                    ready.Dispose();
                }
            }
        }

        /// <summary>Forwards pending packets. Returns false when this capture failed.</summary>
        public bool Drain(Action<byte[]> emit, bool admit)
        {
            while (true)
            {
                if (_capture.GetNextPacketSize(out var pending) != 0)
                {
                    return false;
                }

                if (pending == 0)
                {
                    return true;
                }

                if (_capture.GetBuffer(out var data, out var frames, out var flags, out _, out _) != 0)
                {
                    return false;
                }

                try
                {
                    if (admit && frames > 0)
                    {
                        var pcm = new byte[frames * 4];
                        if ((flags & AudClntBufferFlags.Silent) == 0 && data != IntPtr.Zero)
                        {
                            Marshal.Copy(data, pcm, 0, pcm.Length);
                        }

                        emit(pcm);
                    }
                }
                finally
                {
                    _capture.ReleaseBuffer(frames);
                }
            }
        }

        public void Dispose()
        {
            try { _client.Stop(); } catch (COMException) { /* Already stopped. */ }
            Marshal.ReleaseComObject(_capture);
            Marshal.ReleaseComObject(_client);
            _ready.Dispose();
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WaveFormatEx
    {
        public ushort FormatTag;
        public ushort Channels;
        public uint SamplesPerSec;
        public uint AvgBytesPerSec;
        public ushort BlockAlign;
        public ushort BitsPerSample;
        public ushort ExtraSize;
    }
}
