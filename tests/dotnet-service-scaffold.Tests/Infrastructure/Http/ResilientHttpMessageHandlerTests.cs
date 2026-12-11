#nullable enable

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using DotnetServiceScaffold.Infrastructure.Http;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace DotnetServiceScaffold.Tests.Infrastructure.Http;

/// <summary>
/// Test class for <see cref="ResilientHttpMessageHandler"/>.
/// </summary>
public class ResilientHttpMessageHandlerTests
{
    private const string RequestUri = "https://upstream.example.test/items";
    private const int RetryCount = 2;
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 0, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// Verifies that an idempotent GET is retried after a 503 until the retry budget is spent.
    /// </summary>
    [Fact]
    public async Task SendAsync_WithGetAndServiceUnavailable_AttemptsRetryCountPlusOneTimes()
    {
        // Arrange
        var inner = new CountingHandler(HttpStatusCode.ServiceUnavailable);
        using var invoker = CreateInvoker(inner);
        using var request = new HttpRequestMessage(HttpMethod.Get, RequestUri);

        // Act
        using var response = await invoker.SendAsync(request, CancellationToken.None);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        inner.Attempts.Should().Be(RetryCount + 1);
    }

    /// <summary>
    /// Verifies that a POST is sent once when it fails with 503 and the caller has not opted in to retries.
    /// </summary>
    [Fact]
    public async Task SendAsync_WithPostAndServiceUnavailable_AttemptsOnce()
    {
        // Arrange
        var inner = new CountingHandler(HttpStatusCode.ServiceUnavailable);
        using var invoker = CreateInvoker(inner);
        using var request = new HttpRequestMessage(HttpMethod.Post, RequestUri)
        {
            Content = new StringContent("{}")
        };

        // Act
        using var response = await invoker.SendAsync(request, CancellationToken.None);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        inner.Attempts.Should().Be(1);
    }

    /// <summary>
    /// Verifies that a POST marked with <see cref="ResilienceRequestOptions.AllowRetry"/> is retried
    /// until the retry budget is spent.
    /// </summary>
    [Fact]
    public async Task SendAsync_WithPostAndAllowRetryOption_AttemptsRetryCountPlusOneTimes()
    {
        // Arrange
        var inner = new CountingHandler(HttpStatusCode.ServiceUnavailable);
        using var invoker = CreateInvoker(inner);
        using var request = new HttpRequestMessage(HttpMethod.Post, RequestUri)
        {
            Content = new StringContent("{}")
        };
        request.Options.Set(ResilienceRequestOptions.AllowRetry, true);

        // Act
        using var response = await invoker.SendAsync(request, CancellationToken.None);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        inner.Attempts.Should().Be(RetryCount + 1);
    }

    /// <summary>
    /// Verifies that a non-retried POST failure is still recorded by the circuit breaker,
    /// so repeated failures open the circuit for the origin.
    /// </summary>
    [Fact]
    public async Task SendAsync_WithPostFailuresAtThreshold_OpensCircuitForOrigin()
    {
        // Arrange
        var inner = new CountingHandler(HttpStatusCode.ServiceUnavailable);
        var breakers = CreateRegistry(failureThreshold: 2);
        using var invoker = CreateInvoker(inner, breakers);

        // Act
        for (var i = 0; i < 2; i++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, RequestUri) { Content = new StringContent("{}") };
            using var response = await invoker.SendAsync(request, CancellationToken.None);
        }

        // Assert
        breakers.GetFor(new Uri(RequestUri)).Phase.Should().Be(CircuitBreakerPhase.Open);
    }

    /// <summary>
    /// Verifies that the response body of a retried request remains readable after the call returns,
    /// even though the per-attempt request clone is disposed.
    /// </summary>
    [Fact]
    public async Task SendAsync_WhenSuccessful_ReturnedResponseContentIsReadable()
    {
        // Arrange
        var inner = new CountingHandler(HttpStatusCode.OK, body: "payload");
        using var invoker = CreateInvoker(inner);
        using var request = new HttpRequestMessage(HttpMethod.Get, RequestUri);

        // Act
        using var response = await invoker.SendAsync(request, CancellationToken.None);
        var body = await response.Content.ReadAsStringAsync();

        // Assert
        body.Should().Be("payload");
    }

    /// <summary>
    /// Verifies that a 429 with a delta-seconds Retry-After is retried after exactly that delay, not the backoff.
    /// </summary>
    [Fact]
    public async Task SendAsync_With429AndRetryAfterDelta_RetriesAfterServerRequestedDelay()
    {
        // Arrange
        var inner = new CountingHandler(HttpStatusCode.TooManyRequests, retryAfter: "1");
        var timeProvider = new RecordingTimeProvider(Now);
        using var invoker = CreateInvoker(inner, timeProvider: timeProvider, maxDelayMilliseconds: 5_000);
        using var request = new HttpRequestMessage(HttpMethod.Get, RequestUri);

        // Act
        using var response = await invoker.SendAsync(request, CancellationToken.None);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        inner.Attempts.Should().Be(RetryCount + 1);
        timeProvider.Delays.Should().Equal(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
    }

    /// <summary>
    /// Verifies that a 503 with an HTTP-date Retry-After is retried after the time remaining until that date.
    /// </summary>
    [Fact]
    public async Task SendAsync_With503AndRetryAfterDate_RetriesAfterTimeRemainingUntilDate()
    {
        // Arrange
        var inner = new CountingHandler(HttpStatusCode.ServiceUnavailable, retryAfter: Now.AddSeconds(3).ToString("R"));
        var timeProvider = new RecordingTimeProvider(Now);
        using var invoker = CreateInvoker(inner, timeProvider: timeProvider, maxDelayMilliseconds: 5_000);
        using var request = new HttpRequestMessage(HttpMethod.Get, RequestUri);

        // Act
        using var response = await invoker.SendAsync(request, CancellationToken.None);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        inner.Attempts.Should().Be(RetryCount + 1);
        timeProvider.Delays.Should().Equal(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(3));
    }

    /// <summary>
    /// Verifies that a Retry-After longer than the configured cap returns the 429 immediately without retrying.
    /// </summary>
    [Fact]
    public async Task SendAsync_WithRetryAfterAboveMaxDelay_ReturnsResponseWithoutRetrying()
    {
        // Arrange
        var inner = new CountingHandler(HttpStatusCode.TooManyRequests, retryAfter: "10");
        var timeProvider = new RecordingTimeProvider(Now);
        using var invoker = CreateInvoker(inner, timeProvider: timeProvider, maxDelayMilliseconds: 5_000);
        using var request = new HttpRequestMessage(HttpMethod.Get, RequestUri);

        // Act
        using var response = await invoker.SendAsync(request, CancellationToken.None);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        inner.Attempts.Should().Be(1);
        timeProvider.Delays.Should().BeEmpty();
    }

    private static HttpMessageInvoker CreateInvoker(
        HttpMessageHandler inner,
        CircuitBreakerRegistry? breakers = null,
        TimeProvider? timeProvider = null,
        int maxDelayMilliseconds = 1)
    {
        var handler = new ResilientHttpMessageHandler(
            CreateOptionsMonitor(maxDelayMilliseconds: maxDelayMilliseconds),
            breakers ?? CreateRegistry(failureThreshold: 100),
            NullLogger<ResilientHttpMessageHandler>.Instance,
            timeProvider ?? TimeProvider.System)
        {
            InnerHandler = inner
        };

        return new HttpMessageInvoker(handler);
    }

    private static CircuitBreakerRegistry CreateRegistry(int failureThreshold) =>
        new(CreateOptionsMonitor(failureThreshold));

    private static IOptionsMonitor<ResilienceOptions> CreateOptionsMonitor(int failureThreshold = 100, int maxDelayMilliseconds = 1)
    {
        var options = new ResilienceOptions
        {
            RetryCount = RetryCount,
            BaseDelayMilliseconds = 1,
            MaxDelayMilliseconds = maxDelayMilliseconds,
            PerAttemptTimeoutSeconds = 5,
            CircuitBreakerFailureThreshold = failureThreshold,
            CircuitBreakerBreakDurationSeconds = 30
        };

        var monitor = Substitute.For<IOptionsMonitor<ResilienceOptions>>();
        monitor.CurrentValue.Returns(options);
        return monitor;
    }

    /// <summary>
    /// Inner handler that counts attempts and always returns the same status code.
    /// </summary>
    private sealed class CountingHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _statusCode;
        private readonly string _body;
        private readonly string? _retryAfter;

        public CountingHandler(HttpStatusCode statusCode, string body = "", string? retryAfter = null)
        {
            _statusCode = statusCode;
            _body = body;
            _retryAfter = retryAfter;
        }

        public int Attempts { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Attempts++;
            var response = new HttpResponseMessage(_statusCode)
            {
                Content = new StringContent(_body),
                RequestMessage = request
            };

            if (_retryAfter is not null)
                response.Headers.TryAddWithoutValidation("Retry-After", _retryAfter);

            return Task.FromResult(response);
        }
    }
}
