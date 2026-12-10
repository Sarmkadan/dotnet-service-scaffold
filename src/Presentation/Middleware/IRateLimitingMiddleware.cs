#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =====================================================================

namespace DotnetServiceScaffold.Presentation.Middleware;

/// <summary>
/// Interface for rate limiting middleware that implements a token bucket algorithm per client IP address.
/// </summary>
public interface IRateLimitingMiddleware
{
    /// <summary>
    /// Invokes the rate limiting middleware for the current HTTP request.
    /// </summary>
    /// <param name="context">The HTTP context containing request and response information. Must not be null.</param>
    /// <returns>
    /// A task that completes when the middleware has processed the request.
    /// If the rate limit is exceeded, the response status is set to 429 (Too Many Requests)
    /// and the request pipeline is short-circuited.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="context"/> is null.</exception>
    Task InvokeAsync(HttpContext context);
}