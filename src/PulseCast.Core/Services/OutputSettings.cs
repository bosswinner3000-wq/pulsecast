using PulseCast.App.Capture;
using PulseCast.App.Capture.Wasapi;
using PulseCast.App.Capture.Wgc;
using PulseCast.App.Models;

namespace PulseCast.App.Services;

/// <summary>Rules for the destination, Also send to, and encoder fields of any settings screen.</summary>
internal static class OutputSettingsRules
{
    /// <summary>Server address after the user picks a destination.</summary>
    public static string ServerUrlAfterChange(string? destination, string current, bool developer = true)
    {
        if (!developer && NeedsServerUrl(destination))
        {
            // SRT and WHIP start empty, and an address for another protocol is not carried over.
            if (ShowsProtocolNote(destination)) return string.Empty;
            var typed = current.Trim();
            if (typed.StartsWith("srt:", StringComparison.OrdinalIgnoreCase)
                || typed.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return string.Empty;
        }

        var suggested = OutputDestination.SuggestedServerUrl(destination);
        if (!string.IsNullOrWhiteSpace(suggested)) return suggested;
        // Other platform starts empty unless the user typed the address.
        return ShowsServerUrlHint(destination) && OutputDestination.IsPresetServerUrl(current)
            ? string.Empty
            : current;
    }

    /// <summary>Second server address after the user picks an Also send to destination.</summary>
    public static string AlsoServerUrlAfterChange(string? also, string current, bool developer = true) =>
        ServerUrlAfterChange(also, current, developer);

    public static bool ShowsServerUrlHint(string? destination) =>
        destination == OutputDestination.CustomRtmp;

    /// <summary>Custom destinations need the address even when Advanced is off.</summary>
    public static bool NeedsServerUrl(string? destination) =>
        destination is OutputDestination.CustomRtmp or OutputDestination.CustomSrt or OutputDestination.CustomWhip;

    public static bool ShowsProtocolNote(string? destination) =>
        OutputDestination.ResolveProtocol(destination) is OutputProtocol.Srt or OutputProtocol.Whip;

    public static bool RecordsLocally(string? destination, bool saveCopy) =>
        saveCopy || OutputDestination.IsRecordOnly(destination);

    public static bool IsWhip(string? destination) =>
        OutputDestination.ResolveProtocol(destination) == OutputProtocol.Whip;

    /// <summary>Encoders this PC can use, or null when discovery fails. Start probes again either way.</summary>
    public static async Task<IReadOnlyList<string>?> DiscoverEncodersAsync(string? configuredPath, FfmpegProbe? probe = null)
    {
        try
        {
            if (!FfmpegLocator.TryResolve(configuredPath, out var ffmpegPath))
            {
                return null;
            }

            probe ??= new FfmpegProbe();
            var result = await probe
                .ProbeAsync(ffmpegPath, CancellationToken.None, verifyHardwareRuntime: true)
                .ConfigureAwait(false);
            return string.IsNullOrWhiteSpace(result.Failure) ? EncoderSelectionPolicy.AdvertisedLabels(result) : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Keeps the chosen encoder when it is still offered, otherwise Auto.</summary>
    public static int EncoderIndexAfterDiscovery(IReadOnlyList<string> labels, string? previous)
    {
        int Find(string wanted)
        {
            for (var i = 0; i < labels.Count; i++)
            {
                if (string.Equals(labels[i], wanted, StringComparison.OrdinalIgnoreCase)) return i;
            }

            return -1;
        }

        var index = Find(EncoderLabels.NormalizeSaved(previous));
        if (index < 0) index = Find(EncoderLabels.Auto);
        return Math.Max(0, index);
    }
}

public sealed record AudioEndpointChoice(string Id, string Label)
{
    public override string ToString() => Label;
}

internal static class AudioEndpointChoices
{
    public static AudioEndpointChoice DefaultMicrophone { get; } =
        new(WasapiEndpointEnumerator.DefaultMicrophoneId, "Default microphone");

    public static AudioEndpointChoice DefaultLoopback { get; } =
        new(WasapiEndpointEnumerator.DefaultLoopbackId, "Default desktop audio");

    /// <summary>Defaults first. A failed listing leaves whatever was found.</summary>
    public static (IReadOnlyList<AudioEndpointChoice> Microphones, IReadOnlyList<AudioEndpointChoice> Loopbacks) List()
    {
        var microphones = new List<AudioEndpointChoice> { DefaultMicrophone };
        var loopbacks = new List<AudioEndpointChoice> { DefaultLoopback };
        try
        {
            foreach (var mic in WasapiEndpointEnumerator.EnumerateMicrophones()) microphones.Add(From(mic));
            foreach (var loop in WasapiEndpointEnumerator.EnumerateLoopbackRenderDevices()) loopbacks.Add(From(loop));
        }
        catch
        {
            // Enumeration failure leaves defaults only.
        }

        return (microphones, loopbacks);
    }

    private static AudioEndpointChoice From(AudioEndpointInfo endpoint) =>
        new(endpoint.Id, endpoint.IsDefault ? $"{endpoint.Name} (default)" : endpoint.Name);
}

/// <summary>What a screen picker result means for the chosen source.</summary>
internal sealed record CapturePickResult(bool Keep, string? Label, string Notice)
{
    public static CapturePickResult Describe(CaptureSourceSelection selection, bool hasItem) =>
        selection.Outcome switch
        {
            CaptureSelectionOutcome.Selected when hasItem =>
                new(true, "Your screen: " + selection.DisplayName, selection.Detail ?? "Source selected."),
            CaptureSelectionOutcome.Canceled => new(true, null, selection.Detail ?? "Picker canceled."),
            CaptureSelectionOutcome.Denied =>
                new(false, "Your screen: denied", selection.Detail ?? "Capture access denied."),
            _ => new(false, "Your screen: unsupported", selection.Detail ?? WgcCapability.Describe())
        };
}

/// <summary>
/// Editable output settings for hosts without WinForms controls. Holds keys in memory only,
/// so this is a class without a generated ToString.
/// </summary>
internal sealed class OutputSettings
{
    private readonly StreamPreferences _loaded;

    public OutputSettings(StreamPreferences loaded)
    {
        _loaded = loaded;
        Destination = loaded.Destination;
        ServerUrl = loaded.ServerUrl;
        Encoder = loaded.Encoder;
        BitrateKbps = loaded.BitrateKbps;
        SaveCopy = loaded.RecordLocally;
        RecordingPath = loaded.LocalRecordingPath ?? LocalRecordingPaths.DefaultRecordingPath();
        AlsoSendTo = loaded.AlsoSendTo;
        AlsoServerUrl = loaded.AlsoServerUrl;
        TlsVerify = loaded.TlsVerify;
        TlsCaFilePath = loaded.TlsCaFilePath ?? string.Empty;
    }

    /// <summary>Fills in sample SRT and WHIP addresses.</summary>
    public bool DeveloperDefaults { get; set; } = true;

    public string Destination { get; private set; }
    public string ServerUrl { get; set; }
    public string StreamKey { get; set; } = string.Empty;
    public string Encoder { get; set; }
    public int BitrateKbps { get; set; }
    public bool SaveCopy { get; set; }
    public string RecordingPath { get; set; }
    public string AlsoSendTo { get; private set; }
    public string AlsoServerUrl { get; set; }
    public string AlsoStreamKey { get; set; } = string.Empty;
    public bool TlsVerify { get; set; }
    public string TlsCaFilePath { get; set; }
    public CaptureInputKind InputKind { get; set; } = CaptureInputKind.WindowsCapture;
    public string? MicrophoneId { get; set; } = AudioEndpointChoices.DefaultMicrophone.Id;
    public string? LoopbackId { get; set; } = AudioEndpointChoices.DefaultLoopback.Id;

    public void ChangeDestination(string destination)
    {
        Destination = destination;
        ServerUrl = OutputSettingsRules.ServerUrlAfterChange(destination, ServerUrl, DeveloperDefaults);
        SaveCopy = OutputSettingsRules.RecordsLocally(destination, SaveCopy);
    }

    public void ChangeAlsoSendTo(string also)
    {
        AlsoSendTo = also;
        AlsoServerUrl = OutputSettingsRules.AlsoServerUrlAfterChange(also, AlsoServerUrl, DeveloperDefaults);
    }

    /// <summary>The user chose to send to this SRT server without encryption.</summary>
    public void StopRequiringSrtEncryption(bool also)
    {
        if (also) _loaded.AlsoSrtEncryptionRequired = false;
        else _loaded.SrtEncryptionRequired = false;
    }

    /// <summary>Builds a launch config. Settings this screen does not edit carry over unchanged.</summary>
    public StreamConfig BuildConfig(CaptureSourceChoice? source = null, string? sourceName = null)
    {
        var config = StreamConfig.FromPreferences(_loaded);
        config.ServerUrl = ServerUrl.Trim();
        config.StreamKey = StreamKey;
        config.Encoder = EncoderLabels.NormalizeSaved(Encoder);
        config.BitrateKbps = BitrateKbps;
        config.InputKind = InputKind;
        config.CaptureSourceDisplayName = sourceName;
        config.MicrophoneDeviceId = MicrophoneId;
        config.LoopbackDeviceId = LoopbackId;
        config.CaptureWidth = source?.Width > 0 ? source.Width : 1280;
        config.CaptureHeight = source?.Height > 0 ? source.Height : 720;
        config.Destination = Destination;
        config.Platform = OutputDestination.ToPlatform(Destination);
        config.RecordLocally = OutputSettingsRules.RecordsLocally(Destination, SaveCopy);
        config.LocalRecordingPath = LocalRecordingPaths.PathToPersist(RecordingPath);
        config.TlsVerify = TlsVerify;
        config.TlsCaFilePath = string.IsNullOrWhiteSpace(TlsCaFilePath) ? null : TlsCaFilePath.Trim();
        config.AlsoSendTo = AlsoSendTo;
        config.AlsoServerUrl = AlsoServerUrl.Trim();
        config.AlsoStreamKey = AlsoStreamKey;
        config.SrtEncryptionRequired = SrtEncryption.StillRequired(
            _loaded.SrtEncryptionRequired, _loaded.ServerUrl, config.ServerUrl);
        config.AlsoSrtEncryptionRequired = SrtEncryption.StillRequired(
            _loaded.AlsoSrtEncryptionRequired, _loaded.AlsoServerUrl, config.AlsoServerUrl);
        return config;
    }
}
