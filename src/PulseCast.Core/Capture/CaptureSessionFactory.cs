using System.Runtime.Versioning;
using PulseCast.App.Capture.Wasapi;
using PulseCast.App.Capture.Wgc;
using Windows.Graphics.Capture;

namespace PulseCast.App.Capture;

/// <summary>Builds a <see cref="CaptureSession"/> from a selected WGC item and audio endpoint ids.</summary>
[SupportedOSPlatform("windows10.0.19041")]
public static class CaptureSessionFactory
{
    public static CaptureSession Create(
        GraphicsCaptureItem videoItem,
        string? microphoneDeviceId,
        string? loopbackDeviceId,
        AudioMixer? mixer = null)
    {
        ArgumentNullException.ThrowIfNull(videoItem);
        var (mic, loop) = CreateAudio(microphoneDeviceId, loopbackDeviceId);
        return Create(new WgcCaptureSource(videoItem), mic, loop, mixer);
    }

    internal static CaptureSession Create(
        IVideoCaptureSource? video,
        IAudioCaptureSource? microphone,
        IAudioCaptureSource? loopback,
        AudioMixer? mixer)
        => new(video, microphone, loopback, mixer: mixer) { MonitorPlaybackEnabled = true, RealAudioDevices = true };

    internal static (IAudioCaptureSource? Microphone, IAudioCaptureSource? Loopback) CreateAudio(
        string? microphoneDeviceId,
        string? loopbackDeviceId)
        => CreateAudio(
            microphoneDeviceId,
            loopbackDeviceId,
            WasapiEndpointEnumerator.TryEnumerate(AudioEndpointRole.Microphone),
            WasapiEndpointEnumerator.TryEnumerate(AudioEndpointRole.Loopback));

    /// <summary>A null list means listing failed; an empty list means there are no devices.</summary>
    internal static (IAudioCaptureSource? Microphone, IAudioCaptureSource? Loopback) CreateAudio(
        string? microphoneDeviceId,
        string? loopbackDeviceId,
        IReadOnlyList<AudioEndpointInfo>? microphones,
        IReadOnlyList<AudioEndpointInfo>? loopbacks)
        => (CreateSource(microphoneDeviceId, microphones, WasapiEndpointEnumerator.DefaultMicrophoneId, AudioEndpointRole.Microphone),
            CreateSource(loopbackDeviceId, loopbacks, WasapiEndpointEnumerator.DefaultLoopbackId, AudioEndpointRole.Loopback));

    /// <summary>Null when this PC has no such device, so the session runs without it.</summary>
    private static IAudioCaptureSource? CreateSource(
        string? requestedId,
        IReadOnlyList<AudioEndpointInfo>? list,
        string defaultId,
        AudioEndpointRole role)
    {
        var id = string.IsNullOrWhiteSpace(requestedId) ? defaultId : requestedId;
        if (list is null)
        {
            // Listing failed: open the chosen device, or the Windows default, and fail loudly if that cannot open.
            var isDefault = id.StartsWith("@default/", StringComparison.OrdinalIgnoreCase);
            return new WasapiCaptureSource(new AudioEndpointInfo(id, id, role, isDefault));
        }

        if (list.Count == 0)
        {
            return null;
        }

        return new WasapiCaptureSource(ResolveConcrete(new AudioEndpointInfo(id, id, role, IsDefault: true), list));
    }

    private static AudioEndpointInfo ResolveConcrete(AudioEndpointInfo resolved, IReadOnlyList<AudioEndpointInfo> list)
    {
        if (resolved.Id.StartsWith("@default/", StringComparison.OrdinalIgnoreCase))
        {
            var concrete = list.FirstOrDefault(e => e.IsDefault) ?? list[0];
            return concrete;
        }

        return list.FirstOrDefault(e => string.Equals(e.Id, resolved.Id, StringComparison.OrdinalIgnoreCase))
               ?? list.FirstOrDefault(e => e.IsDefault)
               ?? list[0];
    }
}
