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
        var video = new WgcCaptureSource(videoItem);
        return new CaptureSession(video, mic, loop, mixer: mixer) { MonitorPlaybackEnabled = true };
    }

    internal static (IAudioCaptureSource? Microphone, IAudioCaptureSource? Loopback) CreateAudio(
        string? microphoneDeviceId,
        string? loopbackDeviceId)
    {
        var micInfo = WasapiEndpointEnumerator.ResolveMicrophone(microphoneDeviceId);
        var loopInfo = WasapiEndpointEnumerator.ResolveLoopback(loopbackDeviceId);

        // Resolve() may rewrite Id to the default sentinel; map back to a real device id for WASAPI open.
        var mic = new WasapiCaptureSource(ResolveConcrete(micInfo, WasapiEndpointEnumerator.EnumerateMicrophones()));
        var loop = new WasapiCaptureSource(ResolveConcrete(loopInfo, WasapiEndpointEnumerator.EnumerateLoopbackRenderDevices()));
        return (mic, loop);
    }

    private static AudioEndpointInfo ResolveConcrete(AudioEndpointInfo resolved, IReadOnlyList<AudioEndpointInfo> list)
    {
        if (list.Count == 0)
        {
            return resolved;
        }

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
