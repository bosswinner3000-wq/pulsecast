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

    // ETIMEDOUT in the Windows C runtime. FFmpeg exits with it when nothing accepts the connection.
    public const int ConnectTimedOut = -138;

    public static bool IsTransientRtmpDisconnect(int exitCode)
        => exitCode is Wsaeconnaborted or Wsaeconnreset or Wsaeconnrefused or ConnectTimedOut;

    /// <summary>
    /// True when FFmpeg reports that it could not open the video encoder. FFmpeg opens
    /// its inputs first, so this arrives after the capture pipes have connected.
    /// </summary>
    internal static bool IsVideoEncoderOpenFailure(string? stderr, string encoderId)
    {
        if (string.IsNullOrEmpty(stderr))
        {
            return false;
        }

        foreach (var line in stderr.Split('\n'))
        {
            if (line.Contains("Error while opening encoder", StringComparison.OrdinalIgnoreCase)
                && !line.Contains("aost#", StringComparison.Ordinal)
                && (line.Contains(encoderId, StringComparison.OrdinalIgnoreCase)
                    || !line.Contains("enc:", StringComparison.Ordinal)))
            {
                return true;
            }
        }

        return false;
    }

    public static string Describe(int exitCode)
    {
        return exitCode switch
        {
            Wsaeconnaborted =>
                "RTMP connection to the server was aborted (receiver timed out or closed the publish).",
            Wsaeconnreset =>
                "RTMP connection to the server was reset by the remote host.",
            Wsaeconnrefused or ConnectTimedOut =>
                "RTMP connection to the server was refused.",
            _ => $"FFmpeg exited unexpectedly with code {exitCode}."
        };
    }
}
