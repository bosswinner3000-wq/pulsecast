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
    /// <summary>Longest a remote session can last, however often it is used.</summary>
    public static readonly TimeSpan MaxRemoteLifetime = TimeSpan.FromHours(12);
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
    public const int MaxKnownClients = 16;

    private readonly object _gate = new();
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly Dictionary<string, ClientFailures> _clients = new(StringComparer.OrdinalIgnoreCase);
    private readonly ClientFailures _overflow = new();

    // Clients that already presented the right code. They keep their own counter when the
    // table is full, so an attack that fills it cannot lock out an already paired phone.
    private readonly Dictionary<string, ClientFailures> _known = new(StringComparer.OrdinalIgnoreCase);

    public PairingAttemptLimiter(Func<DateTimeOffset>? utcNow = null)
    {
        _utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
    }

    public bool IsLockedOut(string? clientIp)
    {
        lock (_gate)
        {
            var key = NormalizeClient(clientIp);
            var now = _utcNow();
            if (!_clients.TryGetValue(key, out var state) && !_known.TryGetValue(key, out state))
            {
                Prune(_overflow, now);
                return now < _overflow.LockedUntil;
            }

            Prune(state, now);
            return now < state.LockedUntil;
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
                if (_known.TryGetValue(key, out var known))
                {
                    state = known;
                }
                else if (TryMakeRoom(now))
                {
                    state = new ClientFailures();
                    _clients[key] = state;
                }
                else
                {
                    state = _overflow;
                }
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

    /// <summary>Remembers a client that paired successfully. Never clears failures.</summary>
    public void RecordSuccess(string? clientIp)
    {
        lock (_gate)
        {
            var key = NormalizeClient(clientIp);
            if (_known.Count < MaxKnownClients && !_known.ContainsKey(key))
            {
                _known[key] = new ClientFailures();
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

    private bool TryMakeRoom(DateTimeOffset now)
    {
        if (_clients.Count < MaxTrackedClients)
        {
            return true;
        }

        // Active lockouts stay in the table. When every entry is locked out, new
        // clients share the overflow counter instead of evicting one.
        string? oldest = null;
        var oldestSeen = DateTimeOffset.MaxValue;
        foreach (var pair in _clients)
        {
            if (now >= pair.Value.LockedUntil && pair.Value.LastSeen <= oldestSeen)
            {
                oldest = pair.Key;
                oldestSeen = pair.Value.LastSeen;
            }
        }

        return oldest is not null && _clients.Remove(oldest);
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
