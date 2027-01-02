namespace PulseCast.App.Capture;

/// <summary>
/// Holds only the newest captured frame and reads it back when the output pump asks,
/// once per output slot. The held frame is kept until then, so the last frame before
/// the screen goes static is still delivered. Without an attached pump, frames are
/// read back immediately.
/// </summary>
internal sealed class DeferredFrameReadback<TFrame> : IDisposable where TFrame : class, IDisposable
{
    private readonly object _gate = new();
    private readonly BoundedSampleQueue<VideoFrameSample> _sink;
    private readonly PrivacyGate _privacy;
    private readonly CopyAccounting _copies;
    private readonly Func<TFrame, VideoFrameSample> _read;
    private readonly Action _pull;
    private TFrame? _pending;
    private long _pendingEpoch;
    private bool _closed;

    public DeferredFrameReadback(
        BoundedSampleQueue<VideoFrameSample> sink,
        PrivacyGate privacy,
        CopyAccounting copies,
        Func<TFrame, VideoFrameSample> read)
    {
        _sink = sink;
        _privacy = privacy;
        _copies = copies;
        _read = read;
        _pull = Pull;
        _privacy.PrivacyOffRequested += Discard;
        _sink.SetDeferredProducer(_pull);
    }

    /// <summary>Takes ownership of <paramref name="frame"/>.</summary>
    public void Offer(TFrame frame, bool readNow = false)
    {
        lock (_gate)
        {
            var epoch = _privacy.Epoch;
            if (_closed || !_privacy.TryAdmit())
            {
                Release(frame);
                return;
            }

            ReleasePending();
            _pending = frame;
            _pendingEpoch = epoch;
            if (readNow || !_sink.HasDeferredConsumer)
            {
                Pull();
            }
        }
    }

    public void Discard()
    {
        lock (_gate)
        {
            ReleasePending();
        }
    }

    public void Dispose()
    {
        _privacy.PrivacyOffRequested -= Discard;
        _sink.ClearDeferredProducer(_pull);
        lock (_gate)
        {
            _closed = true;
            ReleasePending();
        }
    }

    private void Pull()
    {
        lock (_gate)
        {
            var frame = _pending;
            if (frame is null)
            {
                return;
            }

            _pending = null;
            try
            {
                if (!IsAdmitted(_pendingEpoch))
                {
                    return;
                }

                var sample = _read(frame);
                var before = _sink.DroppedCount;
                try
                {
                    // Privacy off may have flushed the queue while this frame was being read.
                    lock (_privacy.TransitionLock)
                    {
                        if (IsAdmitted(_pendingEpoch))
                        {
                            _sink.TryEnqueue(sample);
                        }
                        else
                        {
                            sample.Dispose();
                        }
                    }
                }
                catch
                {
                    sample.Dispose();
                    throw;
                }

                if (_sink.DroppedCount > before)
                {
                    _copies.AddDroppedVideo();
                }
            }
            catch
            {
                // Frame path must not crash the capture session; drops are acceptable under pressure.
                _copies.AddDroppedVideo();
            }
            finally
            {
                Release(frame);
            }
        }
    }

    private bool IsAdmitted(long epoch) => _privacy.TryAdmit() && _privacy.Epoch == epoch;

    private void ReleasePending()
    {
        var frame = _pending;
        _pending = null;
        if (frame is not null)
        {
            Release(frame);
        }
    }

    private static void Release(TFrame frame)
    {
        try { frame.Dispose(); } catch { /* ignore teardown faults */ }
    }
}

/// <summary>Exact-size frame buffers. A buffer returns only when its owning sample is disposed.</summary>
internal sealed class FrameBufferPool
{
    private const int MaxRetained = 4;
    private readonly object _gate = new();
    private readonly Stack<byte[]> _free = new();
    private int _length;
    private bool _closed;

    public FrameBufferPool() => Return = ReturnCore;

    public Action<byte[]> Return { get; }

    public byte[] Rent(int length)
    {
        lock (_gate)
        {
            if (length != _length)
            {
                _free.Clear();
                _length = length;
            }

            if (_free.Count > 0)
            {
                return _free.Pop();
            }
        }

        return new byte[length];
    }

    public void Close()
    {
        lock (_gate)
        {
            _closed = true;
            _free.Clear();
        }
    }

    private void ReturnCore(byte[] buffer)
    {
        lock (_gate)
        {
            if (!_closed && buffer.Length == _length && _free.Count < MaxRetained)
            {
                _free.Push(buffer);
            }
        }
    }
}
