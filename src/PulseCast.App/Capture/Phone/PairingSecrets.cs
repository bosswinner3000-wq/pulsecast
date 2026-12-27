using System.Security.Cryptography;
using System.Text;

namespace PulseCast.App.Capture.Phone;

/// <summary>
/// Cryptographic pairing helpers for the local remote. Codes are never compared
/// with ordinal string equality, and failed guesses are rate-limited.
/// </summary>
public static class PairingSecrets
{
    public const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    public const int CodeLength = 6;
    public const int MaxFailedAttempts = 5;
    public static readonly TimeSpan DefaultLifetime = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan FailureWindow = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromSeconds(30);

    public static string GenerateCode()
    {
        Span<char> chars = stackalloc char[CodeLength];
        for (var i = 0; i < chars.Length; i++)
        {
            chars[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        }

        return new string(chars);
    }

    public static bool CodesEqual(string? presented, string expected)
    {
        var left = SHA256.HashData(Encoding.UTF8.GetBytes(Normalize(presented)));
        var right = SHA256.HashData(Encoding.UTF8.GetBytes(Normalize(expected)));
        return CryptographicOperations.FixedTimeEquals(left, right);
    }

    public static string Normalize(string? code) =>
        string.IsNullOrWhiteSpace(code) ? string.Empty : code.Trim().ToUpperInvariant();
}

/// <summary>
/// Per-client pairing lockout. Valid authenticated polls never clear another
/// client's failures. Entries expire and the table stays bounded.
/// </summary>
public sealed class PairingAttemptLimiter
{
    public const int MaxTrackedClients = 256;

    private readonly object _gate = new();
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly Dictionary<string, ClientFailures> _clients = new(StringComparer.OrdinalIgnoreCase);

    public PairingAttemptLimiter(Func<DateTimeOffset>? utcNow = null)
    {
        _utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
    }

    public bool IsLockedOut(string? clientIp)
    {
        lock (_gate)
        {
            var key = NormalizeClient(clientIp);
            if (!_clients.TryGetValue(key, out var state))
            {
                return false;
            }

            Prune(state, _utcNow());
            return _utcNow() < state.LockedUntil;
        }
    }

    public void RecordFailure(string? clientIp)
    {
        lock (_gate)
        {
            var now = _utcNow();
            EvictIfNeeded(now);
            var key = NormalizeClient(clientIp);
            if (!_clients.TryGetValue(key, out var state))
            {
                EvictOldestIfFull();
                state = new ClientFailures();
                _clients[key] = state;
            }

            Prune(state, now);
            state.Failures.Add(now);
            state.LastSeen = now;
            if (state.Failures.Count >= PairingSecrets.MaxFailedAttempts)
            {
                state.LockedUntil = now + PairingSecrets.LockoutDuration;
            }
        }
    }

    internal int TrackedClientCount
    {
        get
        {
            lock (_gate)
            {
                return _clients.Count;
            }
        }
    }

    private void EvictIfNeeded(DateTimeOffset now)
    {
        foreach (var pair in _clients.ToArray())
        {
            Prune(pair.Value, now);
            if (pair.Value.Failures.Count == 0 && now >= pair.Value.LockedUntil)
            {
                _clients.Remove(pair.Key);
            }
        }
    }

    private void EvictOldestIfFull()
    {
        while (_clients.Count >= MaxTrackedClients)
        {
            var oldest = _clients.MinBy(p => p.Value.LastSeen);
            _clients.Remove(oldest.Key);
        }
    }

    private static void Prune(ClientFailures state, DateTimeOffset now)
    {
        if (state.LockedUntil != DateTimeOffset.MinValue)
        {
            if (now < state.LockedUntil)
            {
                return;
            }

            // The lockout has expired, so this client starts with a clean window.
            state.LockedUntil = DateTimeOffset.MinValue;
            state.Failures.Clear();
            return;
        }

        var cutoff = now - PairingSecrets.FailureWindow;
        state.Failures.RemoveAll(at => at <= cutoff);
    }

    private static string NormalizeClient(string? clientIp) =>
        string.IsNullOrWhiteSpace(clientIp) ? "unknown" : clientIp.Trim();

    private sealed class ClientFailures
    {
        public List<DateTimeOffset> Failures { get; } = new();
        public DateTimeOffset LockedUntil { get; set; } = DateTimeOffset.MinValue;
        public DateTimeOffset LastSeen { get; set; }
    }
}
