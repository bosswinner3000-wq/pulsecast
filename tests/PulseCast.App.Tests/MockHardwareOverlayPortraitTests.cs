using System.Diagnostics;
using PulseCast.App.Capture;
using PulseCast.App.Tests.Fakes;
using Xunit;
using Xunit.Abstractions;

namespace PulseCast.App.Tests;

/// <summary>
/// Milestone 2.2 / 2.3 mock visual checks: overlay pixels, portrait crop, and a
/// deterministic 1080p30 vertical compose timing log for Windows CI.
/// </summary>
public class MockHardwareOverlayPortraitTests
{
    private readonly ITestOutputHelper _output;

    public MockHardwareOverlayPortraitTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public async Task ImageAndTextOverlays_LandOnPipeAndPreviewPixels()
    {
        await using var session = new CaptureSession(null, null, null);
        session.Privacy.EnableCapture();

        var preview = new PreviewFrameSlot();
        var layers = new PreviewLayerGraph();
        var image = layers.AddFromCatalog(PreviewLayerKind.Image);
        image.X = 0f;
        image.Y = 0f;
        image.Width = 0.5f;
        image.Height = 0.5f;
        image.SetSolidSource(8, 8, 9, 8, 7);

        var text = layers.AddFromCatalog(PreviewLayerKind.Text);
        text.X = 0f;
        text.Y = 0.5f;
        text.Width = 1f;
        text.Height = 0.5f;
        text.TextContent = "LIVE";

        await using var bridge = new CapturePipeBridge(
            session,
            32,
            16,
            frameRate: 1,
            preview: preview,
            layers: layers);
        bridge.BeginAccept();
        using var client = PipeTestIo.Connect(bridge.VideoPipePath);

        Assert.True(session.VideoQueue.TryEnqueue(
            new VideoFrameSample(32, 16, 1, 1, SyntheticFrames.Solid(32, 16, 1, 2, 3))));
        var pipe = new byte[32 * 16 * 4];
        Assert.Equal(pipe.Length, await PipeTestIo.ReadExactAsync(client, pipe, TimeSpan.FromSeconds(3)));

        Assert.True(preview.TryGetLatest(out var slot, out _, out _));
        Assert.Equal(pipe, slot);

        var imagePixel = SyntheticFrames.Pixel(pipe, 32, 2, 2);
        Assert.Equal(9, imagePixel.B);
        Assert.Equal(8, imagePixel.G);
        Assert.Equal(7, imagePixel.R);

        var textBandChanged = false;
        for (var y = 8; y < 16 && !textBandChanged; y++)
        {
            for (var x = 0; x < 32; x++)
            {
                var p = SyntheticFrames.Pixel(pipe, 32, x, y);
                if (p.B != 1 || p.G != 2 || p.R != 3)
                {
                    textBandChanged = true;
                    break;
                }
            }
        }

        Assert.True(textBandChanged, "Text overlay did not change any portrait/landscape pixels in its band.");
        var untouched = SyntheticFrames.Pixel(pipe, 32, 31, 1);
        Assert.Equal(1, untouched.B);
        Assert.Equal(2, untouched.G);
        Assert.Equal(3, untouched.R);
    }

    [Fact]
    public async Task VerticalSetCrop_ChangesPortraitPixels_WithoutMutatingLandscapePipe()
    {
        await using var session = new CaptureSession(null, null, null);
        session.Privacy.EnableCapture();

        var preview = new PreviewFrameSlot();
        var layers = new PreviewLayerGraph();
        var vertical = new VerticalCanvas(8, 16) { Enabled = true };
        var verticalPreview = new PreviewFrameSlot();

        await using var bridge = new CapturePipeBridge(
            session,
            16,
            8,
            frameRate: 1,
            preview: preview,
            layers: layers,
            verticalCanvas: vertical,
            verticalPreview: verticalPreview);
        bridge.BeginAccept();
        using var client = PipeTestIo.Connect(bridge.VideoPipePath);

        var source = SyntheticFrames.SplitHorizontal(16, 8, leftB: 10, rightB: 200);
        Assert.True(session.VideoQueue.TryEnqueue(new VideoFrameSample(16, 8, 1, 1, source)));
        var firstPipe = new byte[16 * 8 * 4];
        Assert.Equal(firstPipe.Length, await PipeTestIo.ReadExactAsync(client, firstPipe, TimeSpan.FromSeconds(3)));
        Assert.True(preview.TryGetLatest(out var landscapeBefore, out _, out _));
        Assert.Equal(firstPipe, landscapeBefore);

        await WaitForPortraitAsync(verticalPreview);
        Assert.True(verticalPreview.TryGetLatest(out var portraitBefore, out var pw, out var ph));
        Assert.Equal(8, pw);
        Assert.Equal(16, ph);

        vertical.SetCrop(0.5f, 0f, 0f, 0f);

        var deadline = DateTime.UtcNow.AddSeconds(3);
        byte[]? portraitAfter = null;
        var pipeScratch = new byte[16 * 8 * 4];
        var timestamp = 2L;
        while (DateTime.UtcNow < deadline)
        {
            session.VideoQueue.TryEnqueue(new VideoFrameSample(16, 8, timestamp++, 1, (byte[])source.Clone()));
            var read = await PipeTestIo.ReadExactAsync(client, pipeScratch, TimeSpan.FromMilliseconds(200));
            if (read == pipeScratch.Length)
            {
                Assert.Equal(firstPipe, pipeScratch);
            }
            if (verticalPreview.TryGetLatest(out var latest, out _, out _)
                && !latest.AsSpan().SequenceEqual(portraitBefore))
            {
                portraitAfter = latest;
                break;
            }
        }

        Assert.True(preview.TryGetLatest(out var landscapeAfter, out _, out _));
        Assert.Equal(landscapeBefore, landscapeAfter);

        Assert.NotNull(portraitAfter);
        Assert.False(portraitBefore.AsSpan().SequenceEqual(portraitAfter));
        Assert.Equal(200, SyntheticFrames.Pixel(portraitAfter!, 8, 0, 0).B);
    }

    [Fact(Timeout = 20000)]
    public async Task VerticalCompose_1080p30_LogsMeanAndP95Milliseconds()
    {
        await Task.Yield();
        const int landscapeW = 1920;
        const int landscapeH = 1080;
        const int warmup = 5;
        const int measured = 45;

        var source = SyntheticFrames.Patterned(landscapeW, landscapeH);
        var compositor = new D3D11FrameCompositor(landscapeW, landscapeH, CompositionMode.Letterbox);
        var layers = new PreviewLayerGraph();
        var image = layers.AddFromCatalog(PreviewLayerKind.Image);
        image.SetSolidSource(64, 64, 20, 40, 60);
        var vertical = new VerticalCanvas { Enabled = true };
        Assert.Equal(1080, vertical.Width);
        Assert.Equal(1920, vertical.Height);

        // Time only VerticalCanvasCompositor: 1920x1080 landscape base -> 1080x1920 portrait.
        // Landscape compose and landscape overlays stay outside the measured window.
        var landscape = compositor.Compose(source, landscapeW, landscapeH);
        for (var i = 0; i < warmup; i++)
        {
            _ = VerticalCanvasCompositor.Compose(landscape, landscapeW, landscapeH, layers, vertical);
        }

        var samples = new double[measured];
        var telemetry = new PipelineTelemetry();
        for (var i = 0; i < measured; i++)
        {
            var clock = Stopwatch.StartNew();
            var portrait = VerticalCanvasCompositor.Compose(
                landscape,
                landscapeW,
                landscapeH,
                layers,
                vertical,
                telemetry);
            clock.Stop();
            Assert.Equal(1080 * 1920 * 4, portrait.Length);
            samples[i] = clock.Elapsed.TotalMilliseconds;
        }

        Array.Sort(samples);
        var mean = samples.Average();
        var p95Index = Math.Clamp((int)Math.Ceiling(0.95 * measured) - 1, 0, measured - 1);
        var p95 = samples[p95Index];
        var line =
            $"1080p30 vertical compose timing (portrait only, 1920x1080 -> 1080x1920): n={measured} mean={mean:F3} ms/frame p95={p95:F3} ms/frame min={samples[0]:F3} max={samples[^1]:F3}";

        _output.WriteLine(line);
        _output.WriteLine(
            "These numbers are mock-CI CPU portrait-compose costs on the runner, not Dell NVENC/QSV/AMF encode timings.");
        WriteTimingLineForCi(line);

        Assert.Equal(measured, telemetry.VerticalCanvasFrames);
        Assert.True(mean >= 0);
        Assert.True(p95 >= 0);
        Assert.All(samples, sample => Assert.True(double.IsFinite(sample)));
    }

    /// <summary>
    /// xUnit hides ITestOutputHelper for passing tests at normal console verbosity.
    /// Write one line to the process stdout so Windows CI job logs keep the numbers,
    /// and append the same line to GITHUB_STEP_SUMMARY when that file is available.
    /// </summary>
    private static void WriteTimingLineForCi(string line)
    {
        Console.Out.WriteLine(line);
        Console.Out.Flush();

        try
        {
            using var stdout = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
            stdout.WriteLine(line);
        }
        catch (Exception)
        {
            // Testhost may already own the standard output handle.
        }

        var summaryPath = Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY");
        if (!string.IsNullOrWhiteSpace(summaryPath))
        {
            try
            {
                File.AppendAllText(summaryPath, "- " + line + Environment.NewLine);
            }
            catch (Exception)
            {
                // Summary upload is best-effort; the job log line is the required evidence.
            }
        }
    }

    private static async Task WaitForPortraitAsync(PreviewFrameSlot verticalPreview)
    {
        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (DateTime.UtcNow < deadline && !verticalPreview.TryGetLatest(out _, out _, out _))
        {
            await Task.Delay(20);
        }

        Assert.True(
            verticalPreview.TryGetLatest(out _, out _, out _),
            "Portrait preview was not published before the wait deadline.");
    }
}
