using System.Buffers.Binary;
using System.Diagnostics;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;
using Xunit;

namespace PulseCast.Rtmp.Tests;

internal static class MediaCheck
{
    /// <summary>Decodes the first received keyframe with the bundled FFmpeg and returns its center pixel as (Y, U, V).</summary>
    public static (int Y, int U, int V) DecodeFirstFrame(RtmpConnection c, string ffmpeg, string dir, int width, int height)
    {
        var config = c.AvcConfig;
        Assert.NotNull(config);
        var annexB = new MemoryStream();
        void Nal(ReadOnlySpan<byte> nal) { annexB.Write([0, 0, 0, 1]); annexB.Write(nal); }

        var at = 6;
        for (var i = 0; i < (config[5] & 0x1f); i++) at = ReadSet(config, at);
        var ppsCount = config[at++];
        for (var i = 0; i < ppsCount; i++) at = ReadSet(config, at);
        int ReadSet(byte[] b, int p)
        {
            var n = BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(p));
            Nal(b.AsSpan(p + 2, n));
            return p + 2 + n;
        }

        var frames = c.Video;
        Assert.Equal(1, frames[0].Data[0] >> 4); // keyframe
        foreach (var frame in frames.Take(1))
        {
            for (var p = 5; p + 4 <= frame.Data.Length;)
            {
                var n = BinaryPrimitives.ReadInt32BigEndian(frame.Data.AsSpan(p));
                Nal(frame.Data.AsSpan(p + 4, n));
                p += 4 + n;
            }
        }

        var input = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".h264");
        var output = input + ".y4m";
        File.WriteAllBytes(input, annexB.ToArray());
        // The bundle has an H.264 decoder but no H.264 demuxer or raw video encoder.
        // image2 hands it the bytes, and yuv4mpegpipe writes the decoded frame out.
        var info = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
        foreach (var a in new[] { "-y", "-v", "error", "-f", "image2", "-pattern_type", "none", "-c:v", "h264", "-i", input,
                     "-frames:v", "1", "-pix_fmt", "yuv420p", "-strict", "-1", "-f", "yuv4mpegpipe", output })
            info.ArgumentList.Add(a);
        using var process = Process.Start(info)!;
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(10_000)) { process.Kill(); Assert.Fail("Decoding timed out."); }
        Assert.True(process.ExitCode == 0, error.Result);
        var bytes = File.ReadAllBytes(output);
        var header = System.Text.Encoding.ASCII.GetString(bytes, 0, Array.IndexOf(bytes, (byte)'\n'));
        Assert.Contains($" W{width} H{height} ", header);
        var y = bytes.AsSpan().IndexOf("FRAME"u8);
        y += bytes.AsSpan(y).IndexOf((byte)'\n') + 1;
        var luma = width * height;
        var chroma = luma / 4;
        var middle = (height / 4) * (width / 2) + width / 4;
        return (bytes[y + (height / 2) * width + width / 2], bytes[y + luma + middle], bytes[y + luma + chroma + middle]);
    }

    /// <summary>Decodes the received AAC with the Windows decoder and returns its peak level.</summary>
    public static int DecodeAudioPeak(RtmpConnection c, string dir)
    {
        var config = c.AacConfig;
        Assert.NotNull(config);
        var profile = (config[0] >> 3) - 1;
        var rate = (config[0] & 7) << 1 | config[1] >> 7;
        var channels = config[1] >> 3 & 0xf;
        Assert.Equal(1, profile); // AAC-LC
        Assert.Equal(3, rate); // 48 kHz
        Assert.Equal(2, channels);

        var adts = new MemoryStream();
        foreach (var packet in c.Audio)
        {
            var n = packet.Data.Length - 2 + 7;
            adts.Write([0xff, 0xf1, (byte)(profile << 6 | rate << 2 | channels >> 2), (byte)((channels & 3) << 6 | n >> 11),
                (byte)(n >> 3), (byte)((n & 7) << 5 | 0x1f), 0xfc]);
            adts.Write(packet.Data.AsSpan(2));
        }
        var name = Guid.NewGuid().ToString("N");
        File.WriteAllBytes(Path.Combine(dir, name + ".aac"), adts.ToArray());

        Task.Run(async () =>
        {
            var folder = await StorageFolder.GetFolderFromPathAsync(dir);
            var source = await folder.GetFileAsync(name + ".aac");
            var target = await folder.CreateFileAsync(name + ".wav");
            var wav = MediaEncodingProfile.CreateWav(AudioEncodingQuality.High);
            var prepared = await new MediaTranscoder().PrepareFileTranscodeAsync(source, target, wav);
            Assert.True(prepared.CanTranscode, "Windows could not decode the audio: " + prepared.FailureReason);
            await prepared.TranscodeAsync();
        }).WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();

        var bytes = File.ReadAllBytes(Path.Combine(dir, name + ".wav"));
        var data = bytes.AsSpan().IndexOf("data"u8) + 8;
        var peak = 0;
        for (var i = data; i + 1 < bytes.Length; i += 2)
            peak = Math.Max(peak, Math.Abs((int)BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(i))));
        return peak;
    }
}
