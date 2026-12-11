#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DotnetServiceScaffold.Infrastructure.Http;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DotnetServiceScaffold.Tests.Infrastructure.Http;

/// <summary>
/// Tests for the circuit breaker, its registry, and the outbound resilience handler that drives them.
/// Break durations are kept at the minimum of one second that <see cref="ResilienceOptions"/> allows.
/// </summary>
public class ResilienceCircuitBreakerTests
{
    private static readonly Uri Target = new("https://upstream.example.test/items");
    private static readonly TimeSpan BreakDuration = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan BreakDurationWithMargin = BreakDuration + TimeSpan.FromMilliseconds(200);

    /// <summary>
    /// Verifies that the breaker opens once the failure threshold is reached and then rejects
    /// requests with <see cref="BrokenCircuitException"/> without reaching the inner handler.
    /// </summary>
    [Fact]
    public async Task SendAsync_ShouldOpenCircuitAndSkipInnerHandler_WhenFailureThresholdReached()
    {
        // Arrange
        var inner = new ScriptedHandler((_, _, _) => Reply(HttpStatusCode.ServiceUnavailable));
        using var h = CreateHarness(inner, o => o.CircuitBreakerFailureThreshold = 3);

        // Act
        for (var i = 0; i < 3; i++)
        {
            using var response = await SendGetAsync(h);
        }

        Func<Task> act = () => SendGetAsync(h);

        // Assert
        h.Breakers.GetFor(Target).Phase.Should().Be(CircuitBreakerPhase.Open);
        await act.Should().ThrowAsync<BrokenCircuitException>();
        inner.Calls.Should().Be(3);
    }

    /// <summary>
    /// Verifies that after the break duration exactly one probe reaches the inner handler,
    /// and that callers arriving while the probe is in flight are rejected.
    /// </summary>
    [Fact]
    public async Task SendAsync_ShouldAllowSingleProbeAndRejectConcurrentCallers_WhenBreakDurationElapsed()
    {
        // Arrange
        var probeEntered = NewSignal();
        var releaseProbe = NewSignal();
        var inner = new ScriptedHandler(async (call, _, _) =>
        {
            if (call == 1)
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);

            probeEntered.SetResult();
            await releaseProbe.Task;
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var h = CreateHarness(inner, o => o.CircuitBreakerFailureThreshold = 1);
        using var opening = await SendGetAsync(h);
        await Task.Delay(BreakDurationWithMargin);

        var probe = SendGetAsync(h);
        await probeEntered.Task;

        // Act
        var rejections = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => CaptureRejectionAsync(h)));

        // Assert
        rejections.Should().AllBeOfType<BrokenCircuitException>();
        inner.Calls.Should().Be(2);
        probe.IsCompleted.Should().BeFalse();

        releaseProbe.SetResult();
        using var probeResponse = await probe;
        probeResponse.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    /// <summary>
    /// Verifies that a successful half-open probe closes the circuit so that subsequent requests flow normally.
    /// </summary>
    [Fact]
    public async Task SendAsync_ShouldCloseCircuit_WhenProbeSucceeds()
    {
        // Arrange
        var inner = new ScriptedHandler((call, _, _) =>
            Reply(call == 1 ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK));
        using var h = CreateHarness(inner, o => o.CircuitBreakerFailureThreshold = 1);
        using var opening = await SendGetAsync(h);
        await Task.Delay(BreakDurationWithMargin);

        // Act
        using var probe = await SendGetAsync(h);
        using var followUp = await SendGetAsync(h);

        // Assert
        probe.StatusCode.Should().Be(HttpStatusCode.OK);
        followUp.StatusCode.Should().Be(HttpStatusCode.OK);
        h.Breakers.GetFor(Target).Phase.Should().Be(CircuitBreakerPhase.Closed);
        inner.Calls.Should().Be(3);
    }

    /// <summary>
    /// Verifies that a failed half-open probe re-opens the circuit, so the next request is rejected immediately.
    /// </summary>
    [Fact]
    public async Task SendAsync_ShouldReopenCircuit_WhenProbeFails()
    {
        // Arrange
        var inner = new ScriptedHandler((_, _, _) => Reply(HttpStatusCode.ServiceUnavailable));
        using var h = CreateHarness(inner, o => o.CircuitBreakerFailureThreshold = 1);
        using var opening = await SendGetAsync(h);
        await Task.Delay(BreakDurationWithMargin);

        // Act
        using var probe = await SendGetAsync(h);
        Func<Task> act = () => SendGetAsync(h);

        // Assert
        probe.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        h.Breakers.GetFor(Target).Phase.Should().Be(CircuitBreakerPhase.Open);
        await act.Should().ThrowAsync<BrokenCircuitException>();
        inner.Calls.Should().Be(2);
    }

    /// <summary>
    /// Verifies that a probe cancelled by its caller releases the probe slot, so the next request can probe
    /// and close the circuit.
    /// </summary>
    [Fact]
    public async Task SendAsync_ShouldReleaseProbeSlot_WhenProbeCancelledByCaller()
    {
        // Arrange
        var probeEntered = NewSignal();
        var inner = new ScriptedHandler(async (call, _, ct) =>
        {
            if (call == 1)
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);

            if (call == 2)
            {
                probeEntered.SetResult();
                await Task.Delay(Timeout.Infinite, ct);
            }

            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var h = CreateHarness(inner, o => o.CircuitBreakerFailureThreshold = 1);
        using var opening = await SendGetAsync(h);
        await Task.Delay(BreakDurationWithMargin);

        using var cts = new CancellationTokenSource();
        var probe = SendGetAsync(h, cts.Token);
        await probeEntered.Task;
        cts.Cancel();
        Func<Task> cancelled = () => probe;
        await cancelled.Should().ThrowAsync<OperationCanceledException>();

        // Act
        using var retry = await SendGetAsync(h);

        // Assert
        retry.StatusCode.Should().Be(HttpStatusCode.OK);
        h.Breakers.GetFor(Target).Phase.Should().Be(CircuitBreakerPhase.Closed);
        inner.Calls.Should().Be(3);
    }

    /// <summary>
    /// Verifies that URIs differing only by scheme-default port and host letter case map to the same breaker.
    /// </summary>
    [Fact]
    public void GetFor_ShouldReturnSameBreaker_WhenOriginsAreEquivalent()
    {
        // Arrange
        var registry = CreateRegistry();

        // Act
        var first = registry.GetFor(new Uri("https://a:443/x"));
        var second = registry.GetFor(new Uri("https://A/y"));

        // Assert
        second.Should().BeSameAs(first);
    }

    /// <summary>
    /// Verifies that URIs on the same host with different ports map to different breakers.
    /// </summary>
    [Fact]
    public void GetFor_ShouldReturnDifferentBreaker_WhenPortDiffers()
    {
        // Arrange
        var registry = CreateRegistry();

        // Act
        var defaultPort = registry.GetFor(new Uri("https://a:443/x"));
        var otherPort = registry.GetFor(new Uri("https://a:8443/x"));

        // Assert
        otherPort.Should().NotBeSameAs(defaultPort);
    }

    /// <summary>
    /// Verifies that relative URIs are rejected because they do not identify an origin.
    /// </summary>
    [Fact]
    public void GetFor_ShouldThrowArgumentException_WhenUriIsRelative()
    {
        // Arrange
        var registry = CreateRegistry();
        var relative = new Uri("/relative/path", UriKind.Relative);

        // Act
        Action act = () => registry.GetFor(relative);

        // Assert
        act.Should().Throw<ArgumentException>();
    }

    /// <summary>
    /// Verifies that when every attempt exceeds the per-attempt timeout, the final
    /// <see cref="HttpRequestException"/> carries a <see cref="TimeoutException"/> as its inner exception.
    /// </summary>
    [Fact]
    public async Task SendAsync_ShouldThrowHttpRequestExceptionWithTimeoutInner_WhenAttemptTimesOut()
    {
        // Arrange
        var inner = new ScriptedHandler(async (_, _, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var h = CreateHarness(inner, o => o.PerAttemptTimeoutSeconds = 1);
        Func<Task> act = () => SendGetAsync(h);

        // Act
        var thrown = await act.Should().ThrowAsync<HttpRequestException>();

        // Assert
        thrown.Which.Should().NotBeOfType<BrokenCircuitException>();
        thrown.Which.InnerException.Should().BeOfType<TimeoutException>();
    }

    /// <summary>
    /// Verifies that a caller's cancellation surfaces as <see cref="OperationCanceledException"/> and is not
    /// counted as a failure by the breaker, even when the failure threshold is one.
    /// </summary>
    [Fact]
    public async Task SendAsync_ShouldPropagateCancellationWithoutRecordingFailure_WhenCallerCancels()
    {
        // Arrange
        var entered = NewSignal();
        var inner = new ScriptedHandler(async (_, _, ct) =>
        {
            entered.SetResult();
            await Task.Delay(Timeout.Infinite, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var h = CreateHarness(inner, o => o.CircuitBreakerFailureThreshold = 1);
        using var cts = new CancellationTokenSource();
        var pending = SendGetAsync(h, cts.Token);
        await entered.Task;
        cts.Cancel();
        Func<Task> act = () => pending;

        // Act
        await act.Should().ThrowAsync<OperationCanceledException>();

        // Assert
        h.Breakers.GetFor(Target).Phase.Should().Be(CircuitBreakerPhase.Closed);
    }

    /// <summary>
    /// Verifies that every retry of a POST sends the same body and content type as the original request.
    /// </summary>
    [Fact]
    public async Task SendAsync_ShouldResendIdenticalBody_WhenRetryingPost()
    {
        // Arrange
        const string payload = "{\"id\":42}";
        var seen = new List<(string Body, string? MediaType)>();
        var inner = new ScriptedHandler(async (call, request, ct) =>
        {
            var body = await request.Content!.ReadAsStringAsync(ct);
            seen.Add((body, request.Content.Headers.ContentType?.MediaType));
            return new HttpResponseMessage(call < 3 ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK);
        });
        using var h = CreateHarness(inner, o => o.RetryCount = 2);
        using var request = new HttpRequestMessage(HttpMethod.Post, Target)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
        request.Options.Set(ResilienceRequestOptions.AllowRetry, true);

        // Act
        using var response = await h.Invoker.SendAsync(request, CancellationToken.None);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        seen.Should().HaveCount(3);
        seen.Select(s => s.Body).Should().AllBeEquivalentTo(payload);
        seen.Should().OnlyContain(s => s.MediaType == "application/json");
    }

    private static Harness CreateHarness(HttpMessageHandler inner, Action<ResilienceOptions>? configure = null)
    {
        var options = new ResilienceOptions
        {
            RetryCount = 0,
            BaseDelayMilliseconds = 1,
            MaxDelayMilliseconds = 1,
            PerAttemptTimeoutSeconds = 5,
            CircuitBreakerFailureThreshold = 100,
            CircuitBreakerBreakDurationSeconds = (int)BreakDuration.TotalSeconds
        };
        configure?.Invoke(options);

        var monitor = new TestOptionsMonitor<ResilienceOptions>(options);
        var breakers = new CircuitBreakerRegistry(monitor);
        var handler = new ResilientHttpMessageHandler(monitor, breakers, NullLogger<ResilientHttpMessageHandler>.Instance)
        {
            InnerHandler = inner
        };

        return new Harness(new HttpMessageInvoker(handler), breakers);
    }

    private static CircuitBreakerRegistry CreateRegistry() =>
        new(new TestOptionsMonitor<ResilienceOptions>(new ResilienceOptions()));

    private static Task<HttpResponseMessage> SendGetAsync(Harness harness, CancellationToken cancellationToken = default) =>
        harness.Invoker.SendAsync(new HttpRequestMessage(HttpMethod.Get, Target), cancellationToken);

    private static async Task<Exception?> CaptureRejectionAsync(Harness harness)
    {
        try
        {
            using var response = await SendGetAsync(harness);
            return null;
        }
        catch (Exception ex)
        {
            return ex;
        }
    }

    private static Task<HttpResponseMessage> Reply(HttpStatusCode statusCode) =>
        Task.FromResult(new HttpResponseMessage(statusCode));

    private static TaskCompletionSource NewSignal() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private sealed record Harness(HttpMessageInvoker Invoker, CircuitBreakerRegistry Breakers) : IDisposable
    {
        public void Dispose() => Invoker.Dispose();
    }

    /// <summary>
    /// Inner handler whose response is produced by a script that receives the 1-based call number,
    /// the request, and the cancellation token.
    /// </summary>
    private sealed class ScriptedHandler : HttpMessageHandler
    {
        private readonly Func<int, HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _respond;
        private int _calls;

        public ScriptedHandler(Func<int, HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond)
        {
            _respond = respond;
        }

        /// <summary>
        /// Gets the number of requests that reached this inner handler.
        /// </summary>
        public int Calls => Volatile.Read(ref _calls);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var call = Interlocked.Increment(ref _calls);
            return _respond(call, request, cancellationToken);
        }
    }
}
