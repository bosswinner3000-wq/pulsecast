using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace PulseCast.App.Capture.Wasapi;

/// <summary>
/// WASAPI shared-mode capture for a microphone or render-loopback endpoint.
/// Emits s16 stereo chunks (resampled when needed) with monotonic timestamps.
/// </summary>
[SupportedOSPlatform("windows10.0.19041")]
public sealed partial class WasapiCaptureSource : IAudioCaptureSource
{
    private static readonly Guid ClsidMmDeviceEnumerator = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid IidIAudioClient = new("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
    private static readonly Guid IidIAudioCaptureClient = new("C8ADBD64-E71E-48a0-A4DE-185C395CD317");

    private readonly bool _loopback;
    private readonly string _deviceId;
    private readonly CaptureMonotonicClock _clock = new();
    private CancellationTokenSource? _cts;
    private Task? _pump;
    private int _generation;
    private int _lost;

    public WasapiCaptureSource(AudioEndpointInfo endpoint)
    {
        Endpoint = endpoint ?? throw new ArgumentNullException(nameof(endpoint));
        _loopback = endpoint.Role == AudioEndpointRole.Loopback;
        _deviceId = endpoint.Id;
    }

    public AudioEndpointInfo Endpoint { get; }
    public int Generation => Volatile.Read(ref _generation);
    public bool IsLost => Volatile.Read(ref _lost) != 0;

    public event Action? DeviceLost;

    public Task StartAsync(
        BoundedSampleQueue<AudioChunkSample> sink,
        PrivacyGate privacy,
        CopyAccounting copies,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sink);
        ArgumentNullException.ThrowIfNull(privacy);
        ArgumentNullException.ThrowIfNull(copies);

        Interlocked.Increment(ref _generation);
        Interlocked.Exchange(ref _lost, 0);
        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var gen = Generation;
        var token = _cts.Token;
        _pump = Services.DedicatedThread.Run(() => Pump(sink, privacy, copies, gen, token));
        return Task.CompletedTask;
    }

    public async Task StopAsync()
    {
        try { _cts?.Cancel(); } catch { /* ignore */ }
        if (_pump is not null)
        {
            try { await _pump.ConfigureAwait(false); } catch { /* ignore */ }
        }

        _cts?.Dispose();
        _cts = null;
        _pump = null;
    }

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);

    private void Pump(
        BoundedSampleQueue<AudioChunkSample> sink,
        PrivacyGate privacy,
        CopyAccounting copies,
        int generation,
        CancellationToken token)
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;
        IAudioClient? client = null;
        IAudioCaptureClient? capture = null;
        ExcludingCapture? excluding = null;
        long handledRequest = 0;
        long resumeAt = 0;
        _exclusion.Reset();
        try
        {
            var type = Type.GetTypeFromCLSID(ClsidMmDeviceEnumerator)!;
            enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(type)!;

            var hr = ResolveDevice(enumerator, out device);
            if (hr != 0 || device is null)
            {
                MarkLost();
                return;
            }

            var iid = IidIAudioClient;
            hr = device.Activate(ref iid, 1 /*CLSCTX_INPROC_SERVER*/, IntPtr.Zero, out var audioObj);
            if (hr != 0 || audioObj is null)
            {
                MarkLost();
                return;
            }

            client = (IAudioClient)audioObj;
            hr = client.GetMixFormat(out var mixFormatPtr);
            if (hr != 0 || mixFormatPtr == IntPtr.Zero)
            {
                MarkLost();
                return;
            }

            WaveFormatExtensible mix;
            try
            {
                mix = Marshal.PtrToStructure<WaveFormatExtensible>(mixFormatPtr);
            }
            finally
            {
                Marshal.FreeCoTaskMem(mixFormatPtr);
            }

            // Request s16le stereo shared mode when possible; otherwise capture mix format and convert.
            var desired = CreatePcmEx(AudioFormatConverter.TargetSampleRate, AudioFormatConverter.TargetChannels);
            var streamFlags = _loopback ? AudClntStreamFlags.Loopback : AudClntStreamFlags.None;
            var formatPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WaveFormatExtensible>());
            try
            {
                Marshal.StructureToPtr(desired, formatPtr, false);
                hr = client.Initialize(
                    AudClntShareMode.Shared,
                    (AudClntStreamFlags)PreferredStreamFlags(_loopback, mix.nChannels),
                    10_000_000, // 1s buffer
                    0,
                    formatPtr,
                    IntPtr.Zero);

                var useMix = hr != 0;
                if (useMix)
                {
                    var mixPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WaveFormatExtensible>());
                    try
                    {
                        Marshal.StructureToPtr(mix, mixPtr, false);
                        hr = client.Initialize(
                            AudClntShareMode.Shared,
                            streamFlags,
                            10_000_000,
                            0,
                            mixPtr,
                            IntPtr.Zero);
                        if (hr != 0)
                        {
                            MarkLost();
                            return;
                        }
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(mixPtr);
                    }
                }

                var captureIid = IidIAudioCaptureClient;
                hr = client.GetService(ref captureIid, out var captureObj);
                if (hr != 0 || captureObj is null)
                {
                    MarkLost();
                    return;
                }

                capture = (IAudioCaptureClient)captureObj;
                hr = client.Start();
                if (hr != 0)
                {
                    MarkLost();
                    return;
                }

                var sourceRate = useMix ? (int)mix.nSamplesPerSec : AudioFormatConverter.TargetSampleRate;
                var sourceChannels = useMix ? (int)mix.nChannels : AudioFormatConverter.TargetChannels;
                var sourceBits = useMix ? (int)mix.wBitsPerSample : 16;
                var downmix = DownmixFor(
                    _loopback, sourceChannels, mix.wFormatTag == 0xFFFE && mix.cbSize >= 22 ? mix.dwChannelMask : 0);

                void EmitExcluding(byte[] pcm)
                {
                    copies.AddCpuFormatConversion(pcm.Length);
                    var before = sink.DroppedCount;
                    sink.TryEnqueue(new AudioChunkSample(
                        AudioFormatConverter.TargetSampleRate,
                        AudioFormatConverter.TargetChannels,
                        16,
                        _clock.Timestamp100Ns(),
                        generation,
                        pcm,
                        pcm.Length));
                    if (sink.DroppedCount > before)
                    {
                        copies.AddDroppedAudio();
                    }
                }

                while (!token.IsCancellationRequested && Volatile.Read(ref _generation) == generation)
                {
                    if (_loopback)
                    {
                        var request = _exclusion.Request;
                        var wantExclusion = request != 0;
                        if (wantExclusion && request != handledRequest)
                        {
                            handledRequest = request;
                            excluding ??= ExcludingCapture.TryOpen();
                            _exclusion.Answer(request, excluding is not null);
                            if (excluding is not null)
                            {
                                resumeAt = 0;
                            }
                        }
                        else if (!wantExclusion && handledRequest != 0)
                        {
                            handledRequest = 0;
                            _exclusion.Reset();
                            if (excluding is not null)
                            {
                                excluding.Dispose();
                                excluding = null;
                                resumeAt = Environment.TickCount64 + 50;
                            }
                        }

                        // After a failure, endpoint audio stays muted until monitoring has stopped.
                        if (excluding is not null && !excluding.Drain(EmitExcluding, privacy.TryAdmit()))
                        {
                            _exclusion.Answer(handledRequest, false);
                            excluding.Dispose();
                            excluding = null;
                            resumeAt = long.MaxValue;
                        }

                        if (!wantExclusion && resumeAt == long.MaxValue)
                        {
                            resumeAt = Environment.TickCount64 + 50;
                        }
                    }

                    hr = capture.GetNextPacketSize(out var packetFrames);
                    if (hr != 0)
                    {
                        MarkLost();
                        return;
                    }

                    if (packetFrames == 0)
                    {
                        token.WaitHandle.WaitOne(5);
                        continue;
                    }

                    hr = capture.GetBuffer(out var dataPtr, out var numFrames, out var flags, out _, out _);
                    if (hr != 0)
                    {
                        MarkLost();
                        return;
                    }

                    try
                    {
                        if (!privacy.TryAdmit() || excluding is not null
                            || (resumeAt != 0 && Environment.TickCount64 < resumeAt))
                        {
                            continue;
                        }

                        var bytes = (int)(numFrames * sourceChannels * (sourceBits / 8));
                        byte[] stereo;
                        if ((flags & AudClntBufferFlags.Silent) != 0)
                        {
                            // Preserve timeline: emit zeroed PCM for silent packets instead of dropping.
                            stereo = new byte[numFrames * AudioFormatConverter.TargetChannels * 2];
                        }
                        else
                        {
                            var raw = new byte[bytes];
                            Marshal.Copy(dataPtr, raw, 0, bytes);

                            if (sourceBits == 16)
                            {
                                stereo = downmix?.FromS16(raw) ?? AudioFormatConverter.ToS16InterleavedStereo(raw, sourceChannels, 16);
                            }
                            else if (sourceBits == 32)
                            {
                                // Treat as IEEE float mix format (common WASAPI mix).
                                stereo = downmix?.FromFloat32(raw) ?? Float32ToS16Stereo(raw, sourceChannels);
                            }
                            else
                            {
                                continue;
                            }
                        }

                        var resampled = AudioFormatConverter.ResampleS16Stereo(stereo, sourceRate);
                        copies.AddCpuFormatConversion(resampled.Length);

                        var sample = new AudioChunkSample(
                            AudioFormatConverter.TargetSampleRate,
                            AudioFormatConverter.TargetChannels,
                            16,
                            _clock.Timestamp100Ns(),
                            generation,
                            resampled,
                            resampled.Length);

                        var before = sink.DroppedCount;
                        sink.TryEnqueue(sample);
                        if (sink.DroppedCount > before)
                        {
                            copies.AddDroppedAudio();
                        }
                    }
                    finally
                    {
                        capture.ReleaseBuffer(numFrames);
                    }
                }
            }
            finally
            {
                Marshal.FreeHGlobal(formatPtr);
            }
        }
        catch (COMException)
        {
            MarkLost();
        }
        catch (OperationCanceledException)
        {
            // expected on stop
        }
        finally
        {
            _exclusion.Reset();
            excluding?.Dispose();
            try { client?.Stop(); } catch { /* ignore */ }
            if (capture is not null) Marshal.ReleaseComObject(capture);
            if (client is not null) Marshal.ReleaseComObject(client);
            if (device is not null) Marshal.ReleaseComObject(device);
            if (enumerator is not null) Marshal.ReleaseComObject(enumerator);
        }
    }

    private int ResolveDevice(IMMDeviceEnumerator enumerator, out IMMDevice? device)
    {
        device = null;
        var flow = _loopback ? eDataFlow.eRender : eDataFlow.eCapture;
        if (string.IsNullOrWhiteSpace(_deviceId) ||
            _deviceId.StartsWith("@default/", StringComparison.OrdinalIgnoreCase))
        {
            return enumerator.GetDefaultAudioEndpoint(flow, eRole.eConsole, out device);
        }

        return enumerator.GetDevice(_deviceId, out device);
    }

    private void MarkLost()
    {
        if (Interlocked.Exchange(ref _lost, 1) == 0)
        {
            DeviceLost?.Invoke();
        }
    }

    /// <summary>For a surround output, Windows is asked to downmix. The mix format stays the fallback.</summary>
    internal static int PreferredStreamFlags(bool loopback, int mixChannels)
    {
        if (!loopback) return (int)AudClntStreamFlags.None;
        var flags = (int)AudClntStreamFlags.Loopback;
        return mixChannels > 2 ? flags | AutoConvertPcm | SrcDefaultQuality : flags;
    }

    /// <summary>Multichannel inputs are often separate microphones, so only outputs are downmixed.</summary>
    internal static SurroundDownmix? DownmixFor(bool loopback, int channels, uint channelMask)
        => loopback && channels > 2 ? new SurroundDownmix(channels, channelMask) : null;

    private static byte[] Float32ToS16Stereo(ReadOnlySpan<byte> source, int channels)
    {
        var floatsPerFrame = channels;
        var frames = source.Length / (4 * floatsPerFrame);
        var output = new byte[frames * 4];
        for (var f = 0; f < frames; f++)
        {
            var baseIdx = f * floatsPerFrame * 4;
            var leftF = BitConverter.ToSingle(source.Slice(baseIdx, 4));
            var rightF = channels == 1
                ? leftF
                : BitConverter.ToSingle(source.Slice(baseIdx + 4, 4));
            var left = (short)Math.Clamp((int)Math.Round(leftF * short.MaxValue), short.MinValue, short.MaxValue);
            var right = (short)Math.Clamp((int)Math.Round(rightF * short.MaxValue), short.MinValue, short.MaxValue);
            BitConverter.TryWriteBytes(output.AsSpan(f * 4, 2), left);
            BitConverter.TryWriteBytes(output.AsSpan(f * 4 + 2, 2), right);
        }

        return output;
    }

    private static WaveFormatExtensible CreatePcmEx(int rate, int channels)
    {
        var blockAlign = (ushort)(channels * 2);
        return new WaveFormatExtensible
        {
            wFormatTag = 0xFFFE, // WAVE_FORMAT_EXTENSIBLE
            nChannels = (ushort)channels,
            nSamplesPerSec = (uint)rate,
            nAvgBytesPerSec = (uint)(rate * blockAlign),
            nBlockAlign = blockAlign,
            wBitsPerSample = 16,
            cbSize = 22,
            wValidBitsPerSample = 16,
            dwChannelMask = channels == 1 ? 0x4u : 0x3u,
            SubFormat = new Guid("00000001-0000-0010-8000-00AA00389B71") // KSDATAFORMAT_SUBTYPE_PCM
        };
    }

    private enum eDataFlow { eRender = 0, eCapture = 1 }
    private enum eRole { eConsole = 0 }
    private enum AudClntShareMode { Shared = 0 }
    [Flags] private enum AudClntStreamFlags { None = 0, Loopback = 0x00020000 }
    [Flags] private enum AudClntBufferFlags { Silent = 0x2 }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveFormatExtensible
    {
        public ushort wFormatTag;
        public ushort nChannels;
        public uint nSamplesPerSec;
        public uint nAvgBytesPerSec;
        public ushort nBlockAlign;
        public ushort wBitsPerSample;
        public ushort cbSize;
        public ushort wValidBitsPerSample;
        public uint dwChannelMask;
        public Guid SubFormat;
    }

    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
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
        [PreserveSig] int OpenPropertyStore(int access, out IntPtr properties);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out int state);
    }

    [ComImport]
    [Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        [PreserveSig] int Initialize(AudClntShareMode shareMode, AudClntStreamFlags streamFlags, long hnsBufferDuration, long hnsPeriodicity, IntPtr format, IntPtr audioSessionGuid);
        [PreserveSig] int GetBufferSize(out uint bufferSize);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint padding);
        [PreserveSig] int IsFormatSupported(AudClntShareMode shareMode, IntPtr format, out IntPtr closestMatch);
        [PreserveSig] int GetMixFormat(out IntPtr deviceFormat);
        [PreserveSig] int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr eventHandle);
        [PreserveSig] int GetService(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport]
    [Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out uint numFramesToRead, out AudClntBufferFlags flags, out ulong devicePosition, out ulong qpcPosition);
        [PreserveSig] int ReleaseBuffer(uint numFramesRead);
        [PreserveSig] int GetNextPacketSize(out uint numFramesInNextPacket);
    }
}
