namespace PulseCast.App.Services;

/// <summary>
/// Delivers engine events on the UI thread. <c>post</c> must queue the action without blocking.
/// Events that arrive after <see cref="Dispose"/> are dropped.
/// </summary>
internal sealed class SessionEvents : IDisposable
{
    private readonly StreamService _service;
    private readonly Action<Action> _post;
    private readonly Action<StreamStatus> _status;
    private readonly Action<StreamHealthWarning?> _health;
    private readonly Action _lanes;
    private volatile bool _disposed;

    public SessionEvents(
        StreamService service,
        Action<Action> post,
        Action<StreamStatus> status,
        Action<StreamHealthWarning?> health,
        Action lanes)
    {
        _service = service;
        _post = post;
        _status = status;
        _health = health;
        _lanes = lanes;
        service.StatusChanged += OnStatus;
        service.HealthChanged += OnHealth;
        service.Lanes.Changed += OnLanes;
    }

    private void OnStatus(StreamStatus status) => Post(() => _status(status));
    private void OnHealth(StreamHealthWarning? warning) => Post(() => _health(warning));
    private void OnLanes() => Post(_lanes);

    private void Post(Action action)
    {
        if (_disposed) return;
        _post(() =>
        {
            if (!_disposed) action();
        });
    }

    public void Dispose()
    {
        _disposed = true;
        _service.StatusChanged -= OnStatus;
        _service.HealthChanged -= OnHealth;
        _service.Lanes.Changed -= OnLanes;
    }

    /// <summary>Stops any session and releases the engine. Never throws.</summary>
    public static async Task ShutdownAsync(StreamService service, Task? stopInFlight = null)
    {
        try
        {
            if (stopInFlight is not null) await stopInFlight.ConfigureAwait(false);
        }
        catch
        {
            // Best-effort cleanup on close.
        }

        try { await service.DisposeAsync().ConfigureAwait(false); }
        catch
        {
            // Best-effort cleanup on close.
        }
    }
}
