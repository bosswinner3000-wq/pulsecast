using Xunit;
using PulseCast.App.Services;

namespace PulseCast.App.Tests;

public class DiagnosticRedactorTests
{
    [Fact]
    public void Redact_MasksRawAndEncodedSecretsAndDestinations()
    {
        const string secret = "s3cret/key";
        var encoded = Uri.EscapeDataString(secret);
        var input = $"launch rtmp://localhost/live/{secret} also {encoded}";

        var redacted = DiagnosticRedactor.Redact(input, secret);

        Assert.DoesNotContain(secret, redacted, StringComparison.Ordinal);
        Assert.DoesNotContain(encoded, redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("rtmp://", redacted, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(DiagnosticRedactor.Mask, redacted, StringComparison.Ordinal);
        Assert.Contains(DiagnosticRedactor.DestinationMask, redacted, StringComparison.Ordinal);
    }

    [Fact]
    public void Redact_MasksSrtAndWhipDestinations()
    {
        var redacted = DiagnosticRedactor.Redact(
            "srt://127.0.0.1:9000?streamid=x https://edge.example/whip/endpoint");

        Assert.DoesNotContain("srt://", redacted, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("https://edge.example", redacted, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(DiagnosticRedactor.DestinationMask, redacted, StringComparison.Ordinal);
    }

    [Fact]
    public void RedactException_DoesNotLeakSecret()
    {
        const string secret = "super-secret-key";
        var ex = new InvalidOperationException($"failed for {secret}", new Exception(secret));

        var redacted = DiagnosticRedactor.RedactException(ex, secret);

        Assert.DoesNotContain(secret, redacted, StringComparison.Ordinal);
        Assert.Contains(DiagnosticRedactor.Mask, redacted, StringComparison.Ordinal);
    }
}
