using System.IO.Pipes;

namespace PulseCast.App.Tests.Fakes;

internal static class PipeTestIo
{
    /// <summary>Windows CI can delay the first pipe frame under parallel load.</summary>
    public static readonly TimeSpan DefaultReadTimeout = TimeSpan.FromSeconds(8);

    /// <summary>
    /// Deadline for reading until content changes. After a stall the bridge first sends
    /// up to one second of repeated frames, so a minimum number of reads is always allowed.
    /// </summary>
    internal sealed class ReadBudget(TimeSpan timeout)
    {
        private const int MinReads = 64;
        private readonly DateTime _deadline = DateTime.UtcNow + timeout;
        private int _reads;

        public TimeSpan Next()
        {
            var remaining = _deadline - DateTime.UtcNow;
            if (_reads++ < MinReads && remaining < TimeSpan.FromSeconds(2))
            {
                return TimeSpan.FromSeconds(2);
            }

            return remaining;
        }
    }

    public static Stream Connect(string pipePath, int timeoutMs = 5_000)
    {
        var leaf = pipePath;
        const string prefix = @"\\.\pipe\";
        if (leaf.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            leaf = leaf[prefix.Length..];
        }

        var client = new NamedPipeClientStream(".", leaf, PipeDirection.In, PipeOptions.Asynchronous);
        try
        {
            // Do not cancel ConnectAsync. On Windows, cancelling an overlapped named-pipe
            // operation can leave Dispose blocked for the rest of the test host lifetime.
            var connect = client.ConnectAsync();
            var finished = Task.WhenAny(connect, Task.Delay(timeoutMs)).GetAwaiter().GetResult();
            if (finished != connect)
            {
                Close(client);
                throw new TimeoutException("Named pipe connect timed out: " + pipePath);
            }

            connect.GetAwaiter().GetResult();
            return new BoundedPipeClientStream(client);
        }
        catch
        {
            Close(client);
            throw;
        }
    }

    public static async Task<int> ReadExactAsync(Stream stream, byte[] buffer, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        var offset = 0;
        while (offset < buffer.Length)
        {
            var remaining = deadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero)
            {
                break;
            }

            Task<int> read;
            try
            {
                // Leave the read uncancelled. A timed-out overlapped read is released
                // when the server pipe is disposed, and Close() itself is bounded.
                read = stream.ReadAsync(buffer.AsMemory(offset, buffer.Length - offset)).AsTask();
            }
            catch (Exception)
            {
                break;
            }

            var finished = await Task.WhenAny(read, Task.Delay(remaining)).ConfigureAwait(false);
            if (finished != read)
            {
                break;
            }

            int n;
            try
            {
                n = await read.ConfigureAwait(false);
            }
            catch (Exception)
            {
                break;
            }

            if (n == 0)
            {
                break;
            }

            offset += n;
        }

        return offset;
    }

    /// <summary>
    /// Disposes a pipe client without letting a stuck Windows named-pipe Dispose
    /// pin the test host. The dispose runs on a background thread and is abandoned
    /// after two seconds so the test can fail instead of hanging.
    /// </summary>
    public static void Close(NamedPipeClientStream? client)
    {
        if (client is null)
        {
            return;
        }

        var dispose = Task.Run(() =>
        {
            try { client.Dispose(); } catch { /* ignore */ }
        });
        dispose.Wait(TimeSpan.FromSeconds(2));
    }

    public static void Close(Stream? client)
    {
        if (client is null)
        {
            return;
        }

        var dispose = Task.Run(() =>
        {
            try { client.Dispose(); } catch { /* ignore */ }
        });
        dispose.Wait(TimeSpan.FromSeconds(2));
    }

    private sealed class BoundedPipeClientStream : Stream
    {
        private readonly NamedPipeClientStream _inner;

        public BoundedPipeClientStream(NamedPipeClientStream inner) => _inner = inner;

        public override bool CanRead => _inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => _inner.Flush();

        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => _inner.ReadAsync(buffer, cancellationToken);

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => _inner.ReadAsync(buffer, offset, count, cancellationToken);

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                PipeTestIo.Close(_inner);
            }

            base.Dispose(disposing);
        }
    }
}
