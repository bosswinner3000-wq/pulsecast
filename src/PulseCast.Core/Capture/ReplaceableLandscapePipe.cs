using System.IO.Pipes;

namespace PulseCast.App.Capture;

/// <summary>
/// Landscape output for the shared pumps in dual output. The primary publisher can
/// reconnect on a fresh pipe while the pumps keep feeding the vertical lane.
/// While no client is connected, writes fail with <see cref="IOException"/>, which
/// the pumps already treat as a missing landscape client.
/// </summary>
internal sealed class ReplaceableLandscapePipe(Func<NamedPipeServerStream?> current) : Stream
{
    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var pipe = current();
        try
        {
            if (pipe is not { IsConnected: true })
            {
                throw new IOException("Landscape client is not connected.");
            }

            await pipe.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
        }
        // Disposing a pipe cancels its pending write. Only the pump's own token may stop the pump.
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException
                                       or OperationCanceledException
                                   && !cancellationToken.IsCancellationRequested)
        {
            throw new IOException("Landscape pipe was replaced.", ex);
        }
    }

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
