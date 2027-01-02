namespace PulseCast.App.Capture;

/// <summary>
/// Hands exclusion requests to the capture thread. Each request has its own number,
/// so an answer to an earlier request is never taken for the current one.
/// </summary>
internal sealed class CaptureExclusionHandshake
{
    private long _counter;
    private long _request; // 0 = off
    private long _answer; // request number when excluding, negated when unavailable

    public long Request => Interlocked.Read(ref _request);

    public bool IsActive
    {
        get
        {
            var request = Request;
            return request != 0 && Interlocked.Read(ref _answer) == request;
        }
    }

    public long Begin()
    {
        var request = Interlocked.Increment(ref _counter);
        Interlocked.Exchange(ref _request, request);
        return request;
    }

    public void End() => Interlocked.Exchange(ref _request, 0);

    public void Answer(long request, bool excluding)
        => Interlocked.Exchange(ref _answer, excluding ? request : -request);

    public void Reset() => Interlocked.Exchange(ref _answer, 0);

    /// <summary>Null while the capture thread has not answered <paramref name="request"/>.</summary>
    public bool? Result(long request)
    {
        var answer = Interlocked.Read(ref _answer);
        return answer == request ? true : answer == -request ? false : null;
    }
}
