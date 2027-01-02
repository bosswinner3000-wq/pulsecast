using System.Text;

namespace PulseCast.App.Services;

/// <summary>RTMP keys can carry a query, such as <c>key?bandwidthtest=true</c>.</summary>
internal static class StreamKeyQuery
{
    // Short values such as "1" or "true" are settings, and masking them would shred the text.
    private const int MinSecretValueLength = 6;

    public static bool TrySplit(string key, out string name, out string query)
    {
        var at = key.IndexOf('?');
        name = at > 0 ? key[..at] : key;
        query = at > 0 ? key[(at + 1)..] : string.Empty;
        return at > 0;
    }

    /// <summary>Keeps query syntax and existing escapes. Everything else is escaped.</summary>
    public static string Encode(string query)
    {
        var builder = new StringBuilder(query.Length);
        for (var i = 0; i < query.Length; i++)
        {
            var c = query[i];
            if (char.IsAsciiLetterOrDigit(c) || "-._~!$()*+,;=:@/?&".Contains(c)
                || (c == '%' && i + 2 < query.Length && char.IsAsciiHexDigit(query[i + 1]) && char.IsAsciiHexDigit(query[i + 2])))
            {
                builder.Append(c);
                continue;
            }

            var length = char.IsHighSurrogate(c) && i + 1 < query.Length ? 2 : 1;
            builder.Append(Uri.EscapeDataString(query.Substring(i, length)));
            i += length - 1;
        }

        return builder.ToString();
    }

    /// <summary>The whole key and whole query in the forms they may be printed in, longest first.</summary>
    public static IEnumerable<string> WholeForms(string key)
    {
        if (!TrySplit(key, out var name, out var query)) return [];

        var encoded = Encode(query);
        return Ordered(
        [
            Uri.EscapeDataString(name) + "?" + encoded,
            Uri.EscapeDataString(name) + "&" + encoded,
            query,
            encoded,
            Uri.UnescapeDataString(query)
        ]);
    }

    /// <summary>Other forms of a key with a query that must be masked, longest first.</summary>
    public static IEnumerable<string> SecretParts(string key)
    {
        if (!TrySplit(key, out var name, out var query)) return [];

        var parts = new List<string>(WholeForms(key))
        {
            name,
            Uri.EscapeDataString(name)
        };
        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var value = pair[(pair.IndexOf('=') + 1)..];
            if (value.Length < MinSecretValueLength) continue;
            parts.Add(value);
            parts.Add(Encode(value));
            parts.Add(Uri.UnescapeDataString(value));
        }

        return Ordered(parts);
    }

    private static IEnumerable<string> Ordered(IEnumerable<string> parts) =>
        parts.Where(p => p.Length > 0).Distinct(StringComparer.Ordinal).OrderByDescending(p => p.Length);
}
