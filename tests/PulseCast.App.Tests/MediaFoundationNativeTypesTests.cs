using System.Runtime.InteropServices;
using System.Text;
using PulseCast.App.Capture.Camera;
using Xunit;

namespace PulseCast.App.Tests;

public class MediaFoundationNativeTypesTests
{
    private const uint FirstAudioStream = 0xFFFFFFFD;

    [DllImport("mfreadwrite.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int MFCreateSourceReaderFromURL(string url, IntPtr attributes, out IMFSourceReader reader);

    [Fact]
    public void NoMoreTypes_MatchesWhatARealSourceReaderReturns()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pulsecast-mf-{Guid.NewGuid():N}.wav");
        File.WriteAllBytes(path, SilentWav());
        MediaFoundationRuntime.AddRef();
        IMFSourceReader? reader = null;
        try
        {
            MediaFoundationInterop.Check(MFCreateSourceReaderFromURL(path, IntPtr.Zero, out reader));
            MediaFoundationInterop.Check(reader.GetNativeMediaType(FirstAudioStream, 0, out var first));
            MediaFoundationInterop.Release(ref first);

            var end = reader.GetNativeMediaType(FirstAudioStream, 1000, out _);

            Assert.Equal(MediaFoundationInterop.NoMoreTypes, end);
        }
        finally
        {
            MediaFoundationInterop.Release(ref reader);
            MediaFoundationRuntime.Release();
            try { File.Delete(path); } catch (IOException) { }
        }
    }

    private static byte[] SilentWav()
    {
        const int dataLength = 1600;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.ASCII);
        writer.Write("RIFF"u8);
        writer.Write(36 + dataLength);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(8000);
        writer.Write(16000);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(dataLength);
        writer.Write(new byte[dataLength]);
        writer.Flush();
        return stream.ToArray();
    }
}
