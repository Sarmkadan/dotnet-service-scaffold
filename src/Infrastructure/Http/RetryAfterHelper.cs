#nullable enable

using System.Net;
using System.Net.Http;

namespace DotnetServiceScaffold.Infrastructure.Http;

/// <summary>
/// Reads the <c>Retry-After</c> header that an upstream sends with a 429 or 503 response, so retry loops
/// can wait for the pause the server asked for instead of their own backoff schedule.
/// </summary>
internal static class RetryAfterHelper
{
    /// <summary>
    /// Returns the pause requested by the <c>Retry-After</c> header, accepting both the delta-seconds form
    /// and the HTTP-date form.
    /// </summary>
    /// <param name="response">The response to inspect. Its headers are read but not modified.</param>
    /// <param name="timeProvider">Clock used to turn an HTTP-date into a delay relative to now.</param>
    /// <returns>
    /// The requested delay, with an HTTP-date in the past clamped to <see cref="TimeSpan.Zero"/>; or
    /// <see langword="null"/> when the status is not 429 or 503, or the header is missing or malformed.
    /// </returns>
    public static TimeSpan? TryGetDelay(HttpResponseMessage response, TimeProvider timeProvider)
    {
        if (response.StatusCode is not (HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable))
            return null;

        var retryAfter = response.Headers.RetryAfter;
        if (retryAfter is null)
            return null;

        if (retryAfter.Delta is { } delta)
            return delta;

        if (retryAfter.Date is { } date)
        {
            var remaining = date - timeProvider.GetUtcNow();
            return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
        }

        return null;
    }
}
