using System.IO.Pipes;

namespace PulseCast.App.Tests.Fakes;

internal static class PipeTestIo
{
    public static NamedPipeClientStream Connect(string pipePath, int timeoutMs = 5_000)
    {
        var leaf = pipePath;
        const string prefix = @"\\.\pipe\";
        if (leaf.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            leaf = leaf[prefix.Length..];
        }

        var client = new NamedPipeClientStream(".", leaf, PipeDirection.In, PipeOptions.Asynchronous);
        using var cts = new CancellationTokenSource(timeoutMs);
        client.ConnectAsync(cts.Token).GetAwaiter().GetResult();
        return client;
    }

    public static async Task<int> ReadExactAsync(Stream stream, byte[] buffer, TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        var offset = 0;
        try
        {
            while (offset < buffer.Length)
            {
                var n = await stream.ReadAsync(buffer.AsMemory(offset, buffer.Length - offset), cts.Token);
                if (n == 0)
                {
                    break;
                }

                offset += n;
            }
        }
        catch (OperationCanceledException)
        {
            // Caller asserts a short read.
        }

        return offset;
    }
}
