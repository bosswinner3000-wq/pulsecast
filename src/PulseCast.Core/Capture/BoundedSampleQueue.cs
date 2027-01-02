namespace PulseCast.App.Capture;

/// <summary>
/// Bounded FIFO that drops the oldest item when full and disposes dropped <see cref="IDisposable"/> payloads.
/// </summary>
public sealed class BoundedSampleQueue<T> : IDisposable
{
    private readonly Queue<T> _queue;
    private readonly object _gate = new();
    private readonly int _capacity;
    private bool _disposed;
    private long _dropped;

    public BoundedSampleQueue(int capacity)
    {
        if (capacity < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity));
        }

        _capacity = capacity;
        _queue = new Queue<T>(capacity);
    }

    public int Capacity => _capacity;
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _queue.Count;
            }
        }
    }

    public long DroppedCount => Interlocked.Read(ref _dropped);

    public bool TryEnqueue(T item)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_queue.Count >= _capacity)
            {
                var dropped = _queue.Dequeue();
                Interlocked.Increment(ref _dropped);
                DisposeItem(dropped);
            }

            _queue.Enqueue(item);
            return true;
        }
    }

    public bool TryDequeue(out T? item)
    {
        lock (_gate)
        {
            if (_disposed || _queue.Count == 0)
            {
                item = default;
                return false;
            }

            item = _queue.Dequeue();
            return true;
        }
    }

    private Action? _deferredProducer;
    private int _deferredConsumer;

    internal bool HasDeferredConsumer => Volatile.Read(ref _deferredConsumer) != 0;

    internal void SetDeferredProducer(Action pull) => Volatile.Write(ref _deferredProducer, pull);

    internal void ClearDeferredProducer(Action pull) => Interlocked.CompareExchange(ref _deferredProducer, null, pull);

    /// <summary>While attached, a deferring source holds its newest frame until <see cref="PullDeferred"/>.</summary>
    internal void SetDeferredConsumer(bool attached) => Volatile.Write(ref _deferredConsumer, attached ? 1 : 0);

    internal void PullDeferred() => Volatile.Read(ref _deferredProducer)?.Invoke();

    /// <summary>Takes the newest item and disposes every older one.</summary>
    internal bool TryDequeueNewest(out T? item)
    {
        lock (_gate)
        {
            if (_disposed || _queue.Count == 0)
            {
                item = default;
                return false;
            }

            while (_queue.Count > 1)
            {
                DisposeItem(_queue.Dequeue());
            }

            item = _queue.Dequeue();
            return true;
        }
    }

    /// <summary>Removes and disposes every queued item (privacy-off / source closure).</summary>
    public int Flush()
    {
        lock (_gate)
        {
            var count = _queue.Count;
            while (_queue.Count > 0)
            {
                DisposeItem(_queue.Dequeue());
            }

            return count;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            while (_queue.Count > 0)
            {
                DisposeItem(_queue.Dequeue());
            }
        }
    }

    private static void DisposeItem(T item)
    {
        if (item is IDisposable disposable)
        {
            disposable.Dispose();
        }
    }
}
