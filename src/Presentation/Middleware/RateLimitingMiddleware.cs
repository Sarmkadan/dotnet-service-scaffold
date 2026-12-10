#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =====================================================================

using System.Collections.Concurrent;
using System.Threading;

namespace DotnetServiceScaffold.Presentation.Middleware;

/// <summary>
/// Rate limiting middleware that implements a simple token bucket algorithm per IP address.
/// Prevents abuse by limiting the number of requests per time window. Configuration allows
/// different limits for authenticated vs anonymous requests.
/// </summary>
public class RateLimitingMiddleware : IRateLimitingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly RateLimitOptions _options;
    private readonly ILogger<RateLimitingMiddleware> _logger;
    private readonly ConcurrentDictionary<string, TokenBucketState> _buckets = new();
    private readonly TimeProvider _timeProvider;
    private long _requestCount;

    /// <summary>
    /// Initializes a new instance of the <see cref="RateLimitingMiddleware"/> class.
    /// </summary>
    /// <param name="next">The next middleware in the request pipeline.</param>
    /// <param name="options">The rate limiting configuration options.</param>
    /// <param name="logger">The logger used to record rate limiting activity.</param>
    public RateLimitingMiddleware(
        RequestDelegate next,
        RateLimitOptions options,
        ILogger<RateLimitingMiddleware> logger)
        : this(next, options, logger, TimeProvider.System)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="RateLimitingMiddleware"/> class with an explicit time source.
    /// </summary>
    /// <param name="next">The next middleware in the request pipeline.</param>
    /// <param name="options">The rate limiting configuration options.</param>
    /// <param name="logger">The logger used to record rate limiting activity.</param>
    /// <param name="timeProvider">The clock used to refill token buckets.</param>
    internal RateLimitingMiddleware(
        RequestDelegate next,
        RateLimitOptions options,
        ILogger<RateLimitingMiddleware> logger,
        TimeProvider timeProvider)
    {
        _next = next;
        _options = options;
        _logger = logger;
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// Invoke the middleware. Checks the rate limit for the client's IP and either allows
    /// the request or returns 429 Too Many Requests.
    /// </summary>
    /// <param name="context">The HTTP context for the current request.</param>
    /// <returns>A task that represents the asynchronous middleware operation.</returns>
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            _logger.LogInformation("Processing request {Method} {Path}", context.Request.Method, context.Request.Path);

            // Skip rate limiting for specific paths
            if (context.Request.Path.StartsWithSegments(RateLimitingMiddlewareConstants.HealthCheckPath))
            {
                _logger.LogInformation("Skipping rate limiting for health check path {Path}", context.Request.Path);
                await _next(context);
                return;
            }

            var clientId = GetClientIdentifier(context);
            var limit = context.User?.Identity?.IsAuthenticated ?? false
                ? _options.AuthenticatedRequestsPerMinute
                : _options.AnonymousRequestsPerMinute;

            _logger.LogInformation("Checking rate limit for client {ClientId} with limit {Limit} per minute", clientId, limit);

            if (Interlocked.Increment(ref _requestCount) % RateLimitingMiddlewareConstants.IdleBucketSweepInterval == 0)
            {
                EvictIdleBuckets();
            }

            var bucket = _buckets.GetOrAdd(clientId, _ => new TokenBucketState(limit, _timeProvider));
            bucket.SetCapacity(limit);

            if (!bucket.TryTakeToken())
            {
                _logger.LogWarning("Rate limit exceeded for client {ClientId}", clientId);
                context.Response.StatusCode = RateLimitingMiddlewareConstants.StatusCodeTooManyRequests;
                context.Response.ContentType = RateLimitingMiddlewareConstants.JsonContentType;
                var retryAfter = bucket.GetRetryAfterSeconds();
                context.Response.Headers[RateLimitingMiddlewareConstants.RetryAfterHeaderName] = retryAfter.ToString();

                await context.Response.WriteAsJsonAsync(new
                {
                    error = RateLimitingMiddlewareConstants.TooManyRequestsError,
                    message = RateLimitingMiddlewareConstants.RateLimitExceededMessage,
                    retryAfter = retryAfter
                });
                return;
            }

            // Add rate limit headers to response
            context.Response.Headers[RateLimitingMiddlewareConstants.RateLimitLimitHeaderName] = limit.ToString();
            context.Response.Headers[RateLimitingMiddlewareConstants.RateLimitRemainingHeaderName] = bucket.GetRemainingTokens().ToString();

            await _next(context);

            _logger.LogInformation("Request {Method} {Path} processed successfully", context.Request.Method, context.Request.Path);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "An error occurred while processing the request for {Path}", context.Request.Path);
            throw;
        }
    }

    /// <summary>
    /// Number of tracked buckets, for tests.
    /// </summary>
    internal int TrackedBucketCount => _buckets.Count;

    /// <summary>
    /// Removes buckets that are full again. A client whose bucket was removed gets a new full bucket on its
    /// next request, which is what the removed bucket would have allowed, so eviction does not change limits.
    /// </summary>
    internal void EvictIdleBuckets()
    {
        var now = _timeProvider.GetUtcNow();
        foreach (var entry in _buckets)
        {
            if (entry.Value.IsFullAt(now))
            {
                _buckets.TryRemove(entry);
            }
        }
    }

    /// <summary>
    /// Extracts the client identifier from the request. Uses user ID if authenticated,
    /// otherwise uses IP address. This allows per-user rate limiting for API clients.
    /// </summary>
    private string GetClientIdentifier(HttpContext context)
    {
        if (context.User?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
            is string userId && !string.IsNullOrEmpty(userId))
        {
            return $"{RateLimitingMiddlewareConstants.UserPrefix}{userId}";
        }

        var remoteIp = context.Connection.RemoteIpAddress?.ToString() ?? RateLimitingMiddlewareConstants.UnknownIp;
        return $"{RateLimitingMiddlewareConstants.IpPrefix}{remoteIp}";
    }

    /// <summary>
    /// Token bucket state for a specific client.
    /// </summary>
    private sealed class TokenBucketState
    {
        private readonly TimeProvider _timeProvider;
        private readonly object _sync = new();

        public double Tokens { get; set; }
        public DateTimeOffset LastRefillTime { get; set; }
        public int Capacity { get; set; }

        /// <summary>
        /// Tokens added per second. Equals <see cref="Capacity"/> spread over one minute,
        /// so a bucket with a 60/min limit refills one token per second.
        /// </summary>
        public double RefillRatePerSecond { get; private set; }

        public TokenBucketState(int capacity, TimeProvider timeProvider)
        {
            _timeProvider = timeProvider;
            Capacity = capacity;
            RefillRatePerSecond = capacity / (double)RateLimitingMiddlewareConstants.SecondsPerMinute;
            Tokens = capacity;
            LastRefillTime = _timeProvider.GetUtcNow();
        }

        /// <summary>
        /// Applies a new limit to an existing bucket. Tokens accrued so far are settled at the
        /// previous rate, and the balance is clamped to the new capacity. Does nothing when the capacity is unchanged.
        /// </summary>
        /// <param name="capacity">The limit in requests per minute.</param>
        public void SetCapacity(int capacity)
        {
            lock (_sync)
            {
                if (Capacity == capacity)
                    return;

                RefillTokens();
                Capacity = capacity;
                RefillRatePerSecond = capacity / (double)RateLimitingMiddlewareConstants.SecondsPerMinute;
                Tokens = Math.Min(Tokens, Capacity);
            }
        }

        /// <summary>
        /// Reports whether the bucket would hold its full capacity at <paramref name="now"/> if no further requests arrived.
        /// </summary>
        /// <param name="now">The time to evaluate the bucket at.</param>
        /// <returns><see langword="true"/> when the bucket is full or has no refill rate; otherwise <see langword="false"/>.</returns>
        public bool IsFullAt(DateTimeOffset now)
        {
            lock (_sync)
            {
                if (RefillRatePerSecond <= 0)
                    return true;

                var secondsToFull = (Capacity - Tokens) / RefillRatePerSecond;
                return (now - LastRefillTime).TotalSeconds >= secondsToFull;
            }
        }

        /// <summary>
        /// Atomically checks if a request is allowed and decrements tokens if available.
        /// </summary>
        public bool TryTakeToken()
        {
            lock (_sync)
            {
                RefillTokens();
                if (Tokens >= 1)
                {
                    Tokens--;
                    return true;
                }
                return false;
            }
        }

        /// <summary>
        /// Atomically gets remaining tokens.
        /// </summary>
        public int GetRemainingTokens()
        {
            lock (_sync)
            {
                RefillTokens();
                return (int)Math.Floor(Tokens);
            }
        }

        /// <summary>
        /// Atomically gets the retry-after seconds.
        /// </summary>
        public int GetRetryAfterSeconds()
        {
            lock (_sync)
            {
                if (Tokens >= 1)
                    return 0;

                // A zero-capacity bucket never refills; report a full minute instead of dividing by zero.
                if (RefillRatePerSecond <= 0)
                    return RateLimitingMiddlewareConstants.SecondsPerMinute;

                var tokensNeeded = 1 - Tokens;
                var secondsNeeded = tokensNeeded / RefillRatePerSecond;
                return (int)Math.Ceiling(secondsNeeded);
            }
        }

        /// <summary>
        /// Refills the token bucket based on elapsed time since last refill.
        /// </summary>
        private void RefillTokens()
        {
            var now = _timeProvider.GetUtcNow();
            var elapsed = (now - LastRefillTime).TotalSeconds;
            var tokensToAdd = elapsed * RefillRatePerSecond;

            Tokens = Math.Min(Capacity, Tokens + tokensToAdd);
            LastRefillTime = now;
        }

            }
}

/// <summary>
/// Configuration options for rate limiting middleware.
/// </summary>
public class RateLimitOptions
{
    public int AnonymousRequestsPerMinute { get; set; } = 60;
    public int AuthenticatedRequestsPerMinute { get; set; } = 300;
}
