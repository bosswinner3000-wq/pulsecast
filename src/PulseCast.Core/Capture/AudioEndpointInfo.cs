namespace PulseCast.App.Capture;

public enum AudioEndpointRole
{
    Microphone,
    Loopback
}

public sealed record AudioEndpointInfo(
    string Id,
    string Name,
    AudioEndpointRole Role,
    bool IsDefault);
