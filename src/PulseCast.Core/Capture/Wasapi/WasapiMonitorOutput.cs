using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace PulseCast.App.Capture.Wasapi;

[SupportedOSPlatform("windows10.0.19041")]
internal sealed class WasapiMonitorBackend : IMonitorOutputBackend
{
    public IReadOnlyList<AudioEndpointInfo> ListOutputs() => WasapiEndpointEnumerator.EnumerateLoopbackRenderDevices();

    public IMonitorOutput? Open(string deviceId) => WasapiCaptureSource.MonitorOutput.TryOpen(deviceId);
}

public sealed partial class WasapiCaptureSource
{
    private const int AutoConvertPcm = unchecked((int)0x80000000);
    private const int SrcDefaultQuality = 0x08000000;

    /// <summary>Shared-mode WASAPI playback for headphone monitoring.</summary>
    internal sealed class MonitorOutput : IMonitorOutput
    {
        private const int FrameBytes = 4;
        private const int MaxQueuedFrames = 48 * 80; // 80 ms
        private const int LeadInFrames = 48 * 30; // 30 ms of silence after an underrun

        private readonly IAudioClient _client;
        private readonly IAudioRenderClient _render;
        private readonly int _bufferFrames;

        private MonitorOutput(IAudioClient client, IAudioRenderClient render, int bufferFrames)
        {
            _client = client;
            _render = render;
            _bufferFrames = bufferFrames;
        }

        public static MonitorOutput? TryOpen(string deviceId)
        {
            IMMDeviceEnumerator? enumerator = null;
            IMMDevice? device = null;
            IAudioClient? client = null;
            try
            {
                var type = Type.GetTypeFromCLSID(ClsidMmDeviceEnumerator)!;
                enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(type)!;
                if (enumerator.GetDevice(deviceId, out device) != 0 || device is null)
                {
                    return null;
                }

                var iid = IidIAudioClient;
                if (device.Activate(ref iid, 1, IntPtr.Zero, out var obj) != 0 || obj is not IAudioClient opened)
                {
                    return null;
                }

                client = opened;
                if (InitializePcm(client, (AudClntStreamFlags)(AutoConvertPcm | SrcDefaultQuality), 2_000_000) != 0
                    || client.GetBufferSize(out var frames) != 0)
                {
                    return null;
                }

                var renderIid = typeof(IAudioRenderClient).GUID;
                if (client.GetService(ref renderIid, out var renderObj) != 0 || renderObj is not IAudioRenderClient render)
                {
                    return null;
                }

                if (client.Start() != 0)
                {
                    Marshal.ReleaseComObject(render);
                    return null;
                }

                var output = new MonitorOutput(client, render, (int)frames);
                client = null;
                return output;
            }
            finally
            {
                if (client is not null) Marshal.ReleaseComObject(client);
                if (device is not null) Marshal.ReleaseComObject(device);
                if (enumerator is not null) Marshal.ReleaseComObject(enumerator);
            }
        }

        public unsafe bool Write(ReadOnlySpan<byte> pcm)
        {
            if (_client.GetCurrentPadding(out var padding) != 0)
            {
                return false;
            }

            var queued = (int)padding;
            if (queued == 0 && _bufferFrames > LeadInFrames)
            {
                if (_render.GetBuffer(LeadInFrames, out _) != 0
                    || _render.ReleaseBuffer(LeadInFrames, (uint)AudClntBufferFlags.Silent) != 0)
                {
                    return false;
                }

                queued = LeadInFrames;
            }

            var frames = pcm.Length / FrameBytes;
            if (queued + frames > Math.Min(_bufferFrames, MaxQueuedFrames))
            {
                return true; // Drop to keep listening latency low.
            }

            if (_render.GetBuffer((uint)frames, out var data) != 0)
            {
                return false;
            }

            pcm[..(frames * FrameBytes)].CopyTo(new Span<byte>((void*)data, frames * FrameBytes));
            return _render.ReleaseBuffer((uint)frames, 0) == 0;
        }

        public void Dispose()
        {
            try { _client.Stop(); } catch (COMException) { /* Device is gone. */ }
            Marshal.ReleaseComObject(_render);
            Marshal.ReleaseComObject(_client);
        }
    }

    private static int InitializePcm(IAudioClient client, AudClntStreamFlags flags, long bufferDuration)
    {
        var format = CreatePcmEx(AudioFormatConverter.TargetSampleRate, AudioFormatConverter.TargetChannels);
        var ptr = Marshal.AllocHGlobal(Marshal.SizeOf<WaveFormatExtensible>());
        try
        {
            Marshal.StructureToPtr(format, ptr, false);
            return client.Initialize(AudClntShareMode.Shared, flags, bufferDuration, 0, ptr, IntPtr.Zero);
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    [ComImport]
    [Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioRenderClient
    {
        [PreserveSig] int GetBuffer(uint numFramesRequested, out IntPtr data);
        [PreserveSig] int ReleaseBuffer(uint numFramesWritten, uint flags);
    }
}
