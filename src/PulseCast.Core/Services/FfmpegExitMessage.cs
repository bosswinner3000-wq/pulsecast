namespace PulseCast.App.Services;

/// <summary>
/// Maps FFmpeg / Winsock exit codes to Session-facing plain language.
/// </summary>
public static class FfmpegExitMessage
{
    // Windows WSA* codes commonly surface as FFmpeg process exit codes on RTMP I/O failure.
    public const int Wsaeconnaborted = -10053;
    public const int Wsaeconnreset = -10054;
    public const int Wsaeconnrefused = -10061;

    public static bool IsTransientRtmpDisconnect(int exitCode)
        => exitCode is Wsaeconnaborted or Wsaeconnreset or Wsaeconnrefused;

    public static string Describe(int exitCode)
    {
        return exitCode switch
        {
            Wsaeconnaborted =>
                "RTMP connection to the server was aborted (receiver timed out or closed the publish).",
            Wsaeconnreset =>
                "RTMP connection to the server was reset by the remote host.",
            Wsaeconnrefused =>
                "RTMP connection to the server was refused.",
            _ => $"FFmpeg exited unexpectedly with code {exitCode}."
        };
    }
}
