using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using DotnetServiceScaffold.Presentation.Middleware;
using Xunit;

namespace DotnetServiceScaffold.Tests;

public class RateLimitingMiddlewareTests
{
    private readonly RequestDelegate _next;
    private readonly ILogger<RateLimitingMiddleware> _logger;

    public RateLimitingMiddlewareTests()
    {
        _next = _ => Task.CompletedTask;
        _logger = Microsoft.Extensions.Logging.Abstractions.NullLogger<RateLimitingMiddleware>.Instance;
    }

    [Fact]
    public async Task InvokeAsync_SkipsRateLimitingForHealthPath()
    {
        // Arrange
        var context = new DefaultHttpContext();
        context.Request.Path = "/health";
        var options = new RateLimitOptions();
        bool nextInvoked = false;
        RequestDelegate next = _ =>
        {
            nextInvoked = true;
            return Task.CompletedTask;
        };
        var middleware = new RateLimitingMiddleware(next, options, _logger);

        // Act
        await middleware.InvokeAsync(context);

        // Assert
        Assert.True(nextInvoked);
        Assert.DoesNotContain("X-RateLimit-Limit", context.Response.Headers);
        Assert.DoesNotContain("X-RateLimit-Remaining", context.Response.Headers);
    }

    [Fact]
    public async Task InvokeAsync_AllowsRequestWhenTokensAvailable_Anonymous()
    {
        // Arrange
        var context = new DefaultHttpContext();
        context.Request.Path = "/api/test";
        var options = new RateLimitOptions { AnonymousRequestsPerMinute = 60 };
        bool nextInvoked = false;
        RequestDelegate next = _ =>
        {
            nextInvoked = true;
            return Task.CompletedTask;
        };
        var middleware = new RateLimitingMiddleware(next, options, _logger);

        // Act
        await middleware.InvokeAsync(context);

        // Assert
        Assert.True(nextInvoked);
        Assert.Equal(200, context.Response.StatusCode);
        Assert.Equal("60", context.Response.Headers["X-RateLimit-Limit"]);
        Assert.Equal("59", context.Response.Headers["X-RateLimit-Remaining"]);
    }

    [Fact]
    public async Task InvokeAsync_Returns429WhenTokensExhausted_Anonymous()
    {
        // Arrange
        var context = new DefaultHttpContext();
        context.Request.Path = "/api/test";
        // Unique client per test, so the test does not depend on other clients' buckets.
        context.Connection.RemoteIpAddress = new System.Net.IPAddress(Guid.NewGuid().ToByteArray()[..4]);
        var options = new RateLimitOptions { AnonymousRequestsPerMinute = 1 };
        RequestDelegate next = _ =>
        {
            // This tracks if the delegate was called for each request
            // We'll use a closure to track per invocation, but simpler: use a counter
            // Instead, we'll create a new delegate for each test method.
            // We'll handle by resetting a flag before each call.
            // We'll use a class-level flag? Better to use a local variable via closure.
            // We'll restructure: create a new middleware for each request.
            // But we need to share the bucket state? No, the bucket is per clientId.
            // We'll make two separate requests with the same clientId.
            // We'll use a single middleware instance and call InvokeAsync twice.
            // We'll track if next was called for each invocation by checking a flag before and after.
            // We'll do: set a flag to false, call InvokeAsync, then check the flag.
            // We'll do that in the Act section.
            return Task.CompletedTask;
        };
        // We'll use a different approach: create a middleware and call InvokeAsync twice.
        // We'll reset the response between calls.
        var middleware = new RateLimitingMiddleware(_next, options, _logger);

        // Act - first request
        await middleware.InvokeAsync(context);
        // Reset response for second request
        context.Response.Headers.Clear();
        context.Response.StatusCode = 0;

        // Act - second request
        await middleware.InvokeAsync(context);

        // Assert
        Assert.Equal(429, context.Response.StatusCode);
        Assert.StartsWith("application/json", context.Response.Headers.ContentType.ToString());
        Assert.Equal("60", context.Response.Headers["Retry-After"]);
    }

    [Fact]
    public async Task InvokeAsync_AllowsRequestWhenTokensAvailable_Authenticated()
    {
        // Arrange
        var context = new DefaultHttpContext();
        context.Request.Path = "/api/test";
        // Set up authenticated user
        var claims = new List<Claim>
        {
            new Claim(ClaimTypes.NameIdentifier, $"user-{Guid.NewGuid():N}")
        };
        var identity = new ClaimsIdentity(claims, "TestAuth");
        var principal = new ClaimsPrincipal(identity);
        context.User = principal;
        var options = new RateLimitOptions { AuthenticatedRequestsPerMinute = 300 };
        bool nextInvoked = false;
        RequestDelegate next = _ =>
        {
            nextInvoked = true;
            return Task.CompletedTask;
        };
        var middleware = new RateLimitingMiddleware(next, options, _logger);

        // Act
        await middleware.InvokeAsync(context);

        // Assert
        Assert.True(nextInvoked);
        Assert.Equal(200, context.Response.StatusCode);
        Assert.Equal("300", context.Response.Headers["X-RateLimit-Limit"]);
        Assert.Equal("299", context.Response.Headers["X-RateLimit-Remaining"]);
    }

    [Fact]
    public async Task InvokeAsync_Returns429WhenTokensExhausted_Authenticated()
    {
        // Arrange
        var context = new DefaultHttpContext();
        context.Request.Path = "/api/test";
        // Set up authenticated user
        var claims = new List<Claim>
        {
            new Claim(ClaimTypes.NameIdentifier, $"user-{Guid.NewGuid():N}")
        };
        var identity = new ClaimsIdentity(claims, "TestAuth");
        var principal = new ClaimsPrincipal(identity);
        context.User = principal;
        var options = new RateLimitOptions { AuthenticatedRequestsPerMinute = 1 };
        var middleware = new RateLimitingMiddleware(_next, options, _logger);

        // Act - first request
        await middleware.InvokeAsync(context);
        // Reset response
        context.Response.Headers.Clear();
        context.Response.StatusCode = 0;

        // Act - second request
        await middleware.InvokeAsync(context);

        // Assert
        Assert.Equal(429, context.Response.StatusCode);
        Assert.StartsWith("application/json", context.Response.Headers.ContentType.ToString());
        Assert.Equal("60", context.Response.Headers["Retry-After"]);
    }

    [Fact]
    public void GetClientIdentifier_ReturnsUserId_WhenAuthenticated()
    {
        // Arrange
        var context = new DefaultHttpContext();
        var claims = new List<Claim>
        {
            new Claim(ClaimTypes.NameIdentifier, "user123")
        };
        var identity = new ClaimsIdentity(claims, "TestAuth");
        var principal = new ClaimsPrincipal(identity);
        context.User = principal;
        var options = new RateLimitOptions();
        var middleware = new RateLimitingMiddleware(_next, options, _logger);

        // Act
        var identifier = GetPrivateMethod<string>(middleware, "GetClientIdentifier", context);

        // Assert
        Assert.Equal("user:user123", identifier);
    }

    [Fact]
    public void GetClientIdentifier_ReturnsIpAddress_WhenNotAuthenticated()
    {
        // Arrange
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = System.Net.IPAddress.Parse("192.168.1.1");
        var options = new RateLimitOptions();
        var middleware = new RateLimitingMiddleware(_next, options, _logger);

        // Act
        var identifier = GetPrivateMethod<string>(middleware, "GetClientIdentifier", context);

        // Assert
        Assert.Equal("ip:192.168.1.1", identifier);
    }

    [Fact]
    public async Task InvokeAsync_AllowsExactlyOneMoreRequest_AfterOneSecond_WhenLimitIs60PerMinute()
    {
        // Arrange
        var timeProvider = new ManualTimeProvider(DateTimeOffset.UtcNow);
        var ip = RandomIp();
        var middleware = new RateLimitingMiddleware(_next, new RateLimitOptions { AnonymousRequestsPerMinute = 60 }, _logger, timeProvider);
        for (int i = 0; i < 60; i++)
        {
            await middleware.InvokeAsync(CreateAnonymousContext(ip));
        }

        // Act - burst is spent
        var rejected = CreateAnonymousContext(ip);
        await middleware.InvokeAsync(rejected);

        // Assert
        Assert.Equal(429, rejected.Response.StatusCode);
        Assert.Equal("1", rejected.Response.Headers["Retry-After"]);

        // Act - one second later, one token has been refilled
        timeProvider.Advance(TimeSpan.FromSeconds(1));
        var allowed = CreateAnonymousContext(ip);
        await middleware.InvokeAsync(allowed);
        var rejectedAgain = CreateAnonymousContext(ip);
        await middleware.InvokeAsync(rejectedAgain);

        // Assert
        Assert.Equal(200, allowed.Response.StatusCode);
        Assert.Equal(429, rejectedAgain.Response.StatusCode);
    }

    [Fact]
    public async Task InvokeAsync_AppliesNewLimit_WhenLimitChangesForSameClient()
    {
        // Arrange
        var timeProvider = new ManualTimeProvider(DateTimeOffset.UtcNow);
        var ip = RandomIp();
        var options = new RateLimitOptions { AnonymousRequestsPerMinute = 1 };
        var middleware = new RateLimitingMiddleware(_next, options, _logger, timeProvider);
        await middleware.InvokeAsync(CreateAnonymousContext(ip));
        var blocked = CreateAnonymousContext(ip);
        await middleware.InvokeAsync(blocked);
        Assert.Equal(429, blocked.Response.StatusCode);

        // Act - same client now has a 60/min limit, so the empty bucket refills at 1 token/s
        options.AnonymousRequestsPerMinute = 60;
        var stillEmpty = CreateAnonymousContext(ip);
        await middleware.InvokeAsync(stillEmpty);

        // Assert - no time has passed yet, so the request is rejected with the new limit's retry delay
        Assert.Equal(429, stillEmpty.Response.StatusCode);
        Assert.Equal("1", stillEmpty.Response.Headers["Retry-After"]);

        // Act - one second later the request is allowed
        timeProvider.Advance(TimeSpan.FromSeconds(1));
        var context = CreateAnonymousContext(ip);
        await middleware.InvokeAsync(context);

        // Assert
        Assert.Equal(200, context.Response.StatusCode);
        Assert.Equal("60", context.Response.Headers["X-RateLimit-Limit"]);
    }

    [Fact]
    public async Task InvokeAsync_EvictsIdleBucket_OnlyAfterBucketIsFullAgain()
    {
        // Arrange
        var timeProvider = new ManualTimeProvider(DateTimeOffset.UtcNow);
        var middleware = new RateLimitingMiddleware(_next, new RateLimitOptions { AnonymousRequestsPerMinute = 60 }, _logger, timeProvider);
        var ip = RandomIp();
        for (int i = 0; i < 60; i++)
        {
            await middleware.InvokeAsync(CreateAnonymousContext(ip));
        }
        Assert.Equal(1, middleware.TrackedBucketCount);

        // Act - 59 seconds later the bucket has 59 tokens, one short of full
        timeProvider.Advance(TimeSpan.FromSeconds(59));
        middleware.EvictIdleBuckets();

        // Assert
        Assert.Equal(1, middleware.TrackedBucketCount);

        // Act - the 60th second completes the refill and the idle bucket is evicted
        timeProvider.Advance(TimeSpan.FromSeconds(1));
        middleware.EvictIdleBuckets();

        // Assert - the client starts again with a full bucket
        Assert.Equal(0, middleware.TrackedBucketCount);
        var context = CreateAnonymousContext(ip);
        await middleware.InvokeAsync(context);
        Assert.Equal(200, context.Response.StatusCode);
        Assert.Equal("59", context.Response.Headers["X-RateLimit-Remaining"]);
    }

    [Fact]
    public async Task InvokeAsync_SweepsIdleBuckets_OnEveryIdleBucketSweepInterval()
    {
        // Arrange
        var timeProvider = new ManualTimeProvider(DateTimeOffset.UtcNow);
        var middleware = new RateLimitingMiddleware(_next, new RateLimitOptions { AnonymousRequestsPerMinute = 60 }, _logger, timeProvider);
        await middleware.InvokeAsync(CreateAnonymousContext(IpForIndex(0)));
        timeProvider.Advance(TimeSpan.FromMinutes(1));

        // Act - the remaining requests come from new clients and make up one sweep interval
        for (int i = 1; i < RateLimitingMiddlewareConstants.IdleBucketSweepInterval; i++)
        {
            await middleware.InvokeAsync(CreateAnonymousContext(IpForIndex(i)));
        }

        // Assert - the sweep on the last request removed the idle client, and kept the new ones
        Assert.Equal(RateLimitingMiddlewareConstants.IdleBucketSweepInterval - 1, middleware.TrackedBucketCount);
    }

    [Fact]
    public async Task InvokeAsync_DoesNotShareBuckets_BetweenMiddlewareInstances()
    {
        // Arrange
        var timeProvider = new ManualTimeProvider(DateTimeOffset.UtcNow);
        var ip = RandomIp();
        var options = new RateLimitOptions { AnonymousRequestsPerMinute = 1 };
        var first = new RateLimitingMiddleware(_next, options, _logger, timeProvider);
        var second = new RateLimitingMiddleware(_next, options, _logger, timeProvider);
        await first.InvokeAsync(CreateAnonymousContext(ip));

        // Act
        var exhausted = CreateAnonymousContext(ip);
        await first.InvokeAsync(exhausted);
        var independent = CreateAnonymousContext(ip);
        await second.InvokeAsync(independent);

        // Assert
        Assert.Equal(429, exhausted.Response.StatusCode);
        Assert.Equal(200, independent.Response.StatusCode);
    }

    private static System.Net.IPAddress RandomIp()
    {
        // Unique client per test, so the test does not depend on other clients' buckets.
        return new System.Net.IPAddress(Guid.NewGuid().ToByteArray()[..4]);
    }

    private static System.Net.IPAddress IpForIndex(int index)
    {
        return new System.Net.IPAddress(new byte[] { 10, 0, (byte)(index >> 8), (byte)index });
    }

    private static DefaultHttpContext CreateAnonymousContext(System.Net.IPAddress ip)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = "/api/test";
        context.Connection.RemoteIpAddress = ip;
        return context;
    }

    /// <summary>
    /// Clock that only moves when the test advances it.
    /// </summary>
    private sealed class ManualTimeProvider : TimeProvider
    {
        private DateTimeOffset _now;

        public ManualTimeProvider(DateTimeOffset start)
        {
            _now = start;
        }

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now = _now.Add(by);
    }

    // Helper to invoke private methods
    private TResult GetPrivateMethod<TResult>(object obj, string methodName, params object[] parameters)
    {
        var method = obj.GetType().GetMethod(methodName, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        if (method == null)
            throw new MissingMethodException($"Method {methodName} not found on {obj.GetType()}");
        return (TResult)method.Invoke(obj, parameters)!;
    }
}