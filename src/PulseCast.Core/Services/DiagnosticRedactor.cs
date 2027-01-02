using System.Text;
using System.Text.RegularExpressions;

namespace PulseCast.App.Services;

/// <summary>
/// Fail-closed redaction for diagnostics, status text, and launch argument summaries.
/// When secrets are known they are masked; destination URLs are replaced wholesale.
/// </summary>
public static class DiagnosticRedactor
{
    public const string Mask = "***";
    public const string DestinationMask = "[REDACTED_DESTINATION]";
    public const string SafeFailureCode = "REDACTION_UNAVAILABLE";

    private static readonly Regex DestinationUriPattern = new(
        @"(?:rtmps?|srt|whip|https?)://[^\s""']+",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex PairingCodeQueryPattern = new(
        @"([?&]code=)[^&\s""']+",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex SecretQueryPattern = new(
        @"(?i)\b(?:passphrase|password|token|streamid|authorization|auth)=([^&\s""'|:\]]+)",
        RegexOptions.Compiled);

    private static readonly Regex BearerPattern = new(
        @"(?i)(Authorization:\s*Bearer\s+)(\S+)",
        RegexOptions.Compiled);

    private static readonly Regex AuthorizationOptionPattern = new(
        @"(?i)(-authorization\s+)(\S+)",
        RegexOptions.Compiled);

    public static string Redact(string? value, params string?[] secrets)
    {
        try
        {
            if (value is null) return string.Empty;
            if (value.Length == 0) return value;

            var result = value;
            foreach (var secret in secrets)
            {
                if (string.IsNullOrEmpty(secret)) continue;
                result = ReplaceAllOrdinal(result, secret, Mask);

                var escaped = Uri.EscapeDataString(secret);
                if (!string.Equals(escaped, secret, StringComparison.Ordinal))
                {
                    result = ReplaceAllOrdinal(result, escaped, Mask);
                }
            }

            foreach (var secret in secrets)
            {
                if (string.IsNullOrEmpty(secret) || !secret.Contains('?')
                    || secret[..secret.IndexOf('?')].Contains("://", StringComparison.Ordinal)) continue;
                // A query holding an address would be cut apart by the address mask.
                foreach (var whole in StreamKeyQuery.WholeForms(secret))
                {
                    if (DestinationUriPattern.IsMatch(whole)) result = MaskWithAddresses(result, whole);
                }

                // A key part such as "rtmp" must not break an address before it is masked.
                result = DestinationUriPattern.Replace(result, DestinationMask);
                foreach (var part in StreamKeyQuery.SecretParts(secret))
                {
                    result = ReplaceAllOrdinal(result, part, Mask);
                }
            }

            result = BearerPattern.Replace(result, "$1" + Mask);
            result = AuthorizationOptionPattern.Replace(result, "$1" + Mask);
            result = SecretQueryPattern.Replace(result, match =>
            {
                var raw = match.Value;
                var eq = raw.IndexOf('=');
                return eq >= 0 ? raw[..(eq + 1)] + Mask : Mask;
            });
            result = DestinationUriPattern.Replace(result, DestinationMask);
            result = PairingCodeQueryPattern.Replace(result, "$1" + Mask);
            return result;
        }
        catch
        {
            return SafeFailureCode;
        }
    }

    public static string RedactException(Exception? exception, params string?[] secrets)
    {
        try
        {
            if (exception is null) return string.Empty;

            var builder = new StringBuilder();
            for (var current = exception; current is not null; current = current.InnerException)
            {
                if (builder.Length > 0) builder.Append(" -> ");
                builder.Append(current.GetType().Name);
                builder.Append(": ");
                builder.Append(Redact(current.Message, secrets));
            }

            return builder.ToString();
        }
        catch
        {
            return SafeFailureCode;
        }
    }

    /// <summary>Masks <paramref name="whole"/> together with every address it overlaps.</summary>
    private static string MaskWithAddresses(string input, string whole)
    {
        var addresses = DestinationUriPattern.Matches(input);
        var builder = new StringBuilder(input.Length);
        var index = 0;
        int match;
        while ((match = input.IndexOf(whole, index, StringComparison.Ordinal)) >= 0)
        {
            var start = match;
            var end = match + whole.Length;
            foreach (Match address in addresses)
            {
                if (address.Index >= end || address.Index + address.Length <= start) continue;
                start = Math.Max(index, Math.Min(start, address.Index));
                end = Math.Max(end, address.Index + address.Length);
            }

            builder.Append(input, index, start - index).Append(Mask);
            index = end;
        }

        return builder.Append(input, index, input.Length - index).ToString();
    }

    private static string ReplaceAllOrdinal(string input, string secret, string mask)
    {
        if (secret.Length == 0) return input;

        var builder = new StringBuilder(input.Length);
        var index = 0;
        while (index < input.Length)
        {
            var match = input.IndexOf(secret, index, StringComparison.Ordinal);
            if (match < 0)
            {
                builder.Append(input, index, input.Length - index);
                break;
            }

            builder.Append(input, index, match - index);
            builder.Append(mask);
            index = match + secret.Length;
        }

        return builder.ToString();
    }
}
