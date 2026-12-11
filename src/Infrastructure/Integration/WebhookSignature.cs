#nullable enable

// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace DotnetServiceScaffold.Infrastructure.Integration;

/// <summary>
/// Signs webhook payloads and verifies the signature on the receiving side. The signed string is
/// <c>{timestamp}.{webhookId}.{body}</c>, so a captured request stops verifying once its timestamp is
/// outside the receiver's tolerance and cannot be re-sent under a different delivery id.
/// </summary>
public static class WebhookSignature
{
    /// <summary>
    /// Computes the Base64-encoded HMAC-SHA256 of <c>{timestamp}.{webhookId}.{body}</c>, using UTF-8 bytes.
    /// </summary>
    /// <param name="timestamp">Unix time in whole seconds (UTC) that is sent in the timestamp header.</param>
    /// <param name="webhookId">The delivery identifier sent in the webhook id header.</param>
    /// <param name="body">The exact JSON request body.</param>
    /// <param name="secret">The shared secret. Must not be empty.</param>
    /// <returns>The Base64-encoded signature, without the algorithm prefix.</returns>
    internal static string Compute(long timestamp, string webhookId, string body, string secret)
    {
        ArgumentException.ThrowIfNullOrEmpty(secret);

        var signedContent = $"{timestamp.ToString(CultureInfo.InvariantCulture)}.{webhookId}.{body}";
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        return Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(signedContent)));
    }

    /// <summary>
    /// Verifies a received webhook request: checks that the timestamp is within <paramref name="tolerance"/>
    /// of the current time in either direction, then compares the expected and received signatures in constant time.
    /// </summary>
    /// <param name="body">The raw request body, decoded as UTF-8, exactly as it was received.</param>
    /// <param name="headers">The request headers. Names are matched case-insensitively.</param>
    /// <param name="secret">The shared secret the sender signed with. Must not be empty.</param>
    /// <param name="tolerance">The largest allowed difference between the timestamp and the current time. Must not be negative.</param>
    /// <returns>
    /// <see langword="true"/> when the signature, timestamp and webhook id headers are present, the timestamp is within
    /// tolerance, and the signature matches; otherwise, <see langword="false"/>. Malformed headers return <see langword="false"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="body"/> or <paramref name="headers"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="secret"/> is null or empty.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="tolerance"/> is negative.</exception>
    public static bool Verify(string body, IEnumerable<KeyValuePair<string, string>> headers, string secret, TimeSpan tolerance)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentException.ThrowIfNullOrEmpty(secret);
        if (tolerance < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(tolerance), "Tolerance must not be negative.");
        }

        var timestampValue = FindHeader(headers, WebhookClientConstants.TimestampHeaderName);
        var webhookId = FindHeader(headers, WebhookClientConstants.WebhookIdHeader);
        var signatureValue = FindHeader(headers, WebhookClientConstants.SignatureHeaderName);
        if (timestampValue is null || webhookId is null || signatureValue is null)
        {
            return false;
        }

        // Digits only: rules out signs, so the subtraction below cannot overflow.
        if (!long.TryParse(timestampValue, NumberStyles.None, CultureInfo.InvariantCulture, out var timestamp))
        {
            return false;
        }

        var currentTime = TimeProvider.System.GetUtcNow().ToUnixTimeSeconds();
        if (Math.Abs(currentTime - timestamp) > tolerance.TotalSeconds)
        {
            return false;
        }

        var prefix = $"{WebhookClientConstants.SignatureAlgorithm}=";
        if (!signatureValue.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var expected = Encoding.UTF8.GetBytes(Compute(timestamp, webhookId, body, secret));
        var received = Encoding.UTF8.GetBytes(signatureValue[prefix.Length..]);
        return CryptographicOperations.FixedTimeEquals(expected, received);
    }

    /// <summary>
    /// Returns the value of the first header whose name matches, ignoring case.
    /// </summary>
    private static string? FindHeader(IEnumerable<KeyValuePair<string, string>> headers, string name)
    {
        foreach (var header in headers)
        {
            if (string.Equals(header.Key, name, StringComparison.OrdinalIgnoreCase))
            {
                return header.Value;
            }
        }

        return null;
    }
}
