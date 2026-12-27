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

/// <summary>Counts failed pairing attempts and locks out further guesses for a short window.</summary>
public sealed class PairingAttemptLimiter
{
    private readonly object _gate = new();
    private readonly Func<DateTimeOffset> _utcNow;
    private int _failures;
    private DateTimeOffset _lockedUntil;

    public PairingAttemptLimiter(Func<DateTimeOffset>? utcNow = null)
    {
        _utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
    }

    public bool IsLockedOut
    {
        get
        {
            lock (_gate)
            {
                return _utcNow() < _lockedUntil;
            }
        }
    }

    public void RecordFailure()
    {
        lock (_gate)
        {
            _failures++;
            if (_failures >= PairingSecrets.MaxFailedAttempts)
            {
                _lockedUntil = _utcNow() + PairingSecrets.LockoutDuration;
                _failures = 0;
            }
        }
    }

    public void RecordSuccess()
    {
        lock (_gate)
        {
            _failures = 0;
            _lockedUntil = DateTimeOffset.MinValue;
        }
    }
}
