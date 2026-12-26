using PulseCast.App.Services;

namespace PulseCast.App.Tests;

/// <summary>Writes a tiny MP4-looking container so save-path tests do not need FFmpeg.</summary>
internal sealed class StubReplayMp4Muxer : IReplayMp4Muxer
{
    public bool Fail { get; set; }

    public bool TryMux(IReadOnlyList<ReplayJpegFrame> frames, string outputPath, out string? error)
    {
        if (Fail)
        {
            error = "FFmpeg could not write a playable replay MP4.";
            return false;
        }

        // Minimal ftyp + moov boxes so LooksLikeMp4 succeeds.
        var bytes = new byte[]
        {
            0x00, 0x00, 0x00, 0x18,
            (byte)'f', (byte)'t', (byte)'y', (byte)'p',
            (byte)'i', (byte)'s', (byte)'o', (byte)'m',
            0x00, 0x00, 0x00, 0x00,
            (byte)'i', (byte)'s', (byte)'o', (byte)'m',
            (byte)'m', (byte)'p', (byte)'4', (byte)'1',
            0x00, 0x00, 0x00, 0x08,
            (byte)'m', (byte)'o', (byte)'o', (byte)'v'
        };
        File.WriteAllBytes(outputPath, bytes);
        error = null;
        return true;
    }
}
