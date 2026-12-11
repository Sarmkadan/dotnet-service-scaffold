#nullable enable

using System.Net;
using Microsoft.Extensions.Options;
using Serilog;

namespace DotnetServiceScaffold.Infrastructure.Http;

/// <summary>
/// Delegating handler that wraps outbound HTTP calls with a resilience pipeline:
/// a per-attempt timeout, exponential backoff with jitter for transient failures
/// (5xx responses, HTTP 408, and network-level <see cref="HttpRequestException"/>s),
/// and a circuit breaker per upstream origin that short-circuits requests once that target is
/// consistently unavailable.
/// </summary>
/// <remarks>
/// Only idempotent methods (GET, HEAD, OPTIONS, PUT, DELETE, TRACE) are retried, unless the request
/// sets <see cref="ResilienceRequestOptions.AllowRetry"/>. Failures are recorded by the circuit breaker
/// whether or not the request is retried.
/// The current <see cref="ResilienceOptions"/> value is read for each request, allowing
/// updated resilience settings to be applied without recreating the handler.
/// </remarks>
public class ResilientHttpMessageHandler : DelegatingHandler
{
    private readonly IOptionsMonitor<ResilienceOptions> _optionsMonitor;
    private readonly CircuitBreakerRegistry _circuitBreakers;
    private readonly ILogger<ResilientHttpMessageHandler> _logger;
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="ResilientHttpMessageHandler"/> class.
    /// </summary>
    /// <param name="optionsMonitor">Live-reloadable resilience configuration.</param>
    /// <param name="circuitBreakers">Registry providing the circuit breaker for each upstream origin.</param>
    /// <param name="logger">Logger used to record retry and circuit-breaker events.</param>
    /// <exception cref="ArgumentNullException">
    /// Any of <paramref name="optionsMonitor"/>, <paramref name="circuitBreakers"/>, or
    /// <paramref name="logger"/> is <see langword="null"/>.
    /// </exception>
    public ResilientHttpMessageHandler(
        IOptionsMonitor<ResilienceOptions> optionsMonitor,
        CircuitBreakerRegistry circuitBreakers,
        ILogger<ResilientHttpMessageHandler> logger)
        : this(optionsMonitor, circuitBreakers, logger, TimeProvider.System)
    {
    }

    /// <summary>
    /// Initializes a new instance with an explicit clock, so retry delays can be observed in tests.
    /// </summary>
    /// <param name="optionsMonitor">Live-reloadable resilience configuration.</param>
    /// <param name="circuitBreakers">Registry providing the circuit breaker for each upstream origin.</param>
    /// <param name="logger">Logger used to record retry and circuit-breaker events.</param>
    /// <param name="timeProvider">Clock used for retry delays and for resolving HTTP-date <c>Retry-After</c> values.</param>
    internal ResilientHttpMessageHandler(
        IOptionsMonitor<ResilienceOptions> optionsMonitor,
        CircuitBreakerRegistry circuitBreakers,
        ILogger<ResilientHttpMessageHandler> logger,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(optionsMonitor);
        ArgumentNullException.ThrowIfNull(circuitBreakers);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _optionsMonitor = optionsMonitor;
        _circuitBreakers = circuitBreakers;
        _logger = logger;
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// Sends the request, applying the retry, timeout, and circuit-breaker policy.
    /// </summary>
    /// <param name="request">The outbound HTTP request.</param>
    /// <param name="cancellationToken">Cancellation token for the overall operation.</param>
    /// <returns>The final <see cref="HttpResponseMessage"/> once a successful or non-retryable outcome is reached.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> or its <see cref="HttpRequestMessage.RequestUri"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="request"/> does not have an absolute <see cref="HttpRequestMessage.RequestUri"/>.</exception>
    /// <exception cref="BrokenCircuitException">The circuit breaker for the request's origin is currently open.</exception>
    /// <exception cref="HttpRequestException">All retry attempts were exhausted with a transient failure.</exception>
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.RequestUri);

        var options = _optionsMonitor.CurrentValue;
        var circuitBreaker = _circuitBreakers.GetFor(request.RequestUri);
        var maxRetries = IsRetryAllowed(request) ? options.RetryCount : 0;
        var attempt = 0;
        Exception? lastException = null;
        HttpResponseMessage? lastResponse = null;

        while (attempt <= maxRetries)
        {
            attempt++;

            if (!circuitBreaker.TryEnter(out var isProbe))
            {
                throw new BrokenCircuitException(
                    $"Circuit breaker is open for {request.RequestUri.GetLeftPart(UriPartial.Authority)}; request rejected without attempting the call.");
            }

            using var attemptCts = new CancellationTokenSource(TimeSpan.FromSeconds(options.PerAttemptTimeoutSeconds));
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, attemptCts.Token);
            var verdictRecorded = false;

            try
            {
                using var cloned = await CloneRequestAsync(request).ConfigureAwait(false);
                var response = await base.SendAsync(cloned, linkedCts.Token).ConfigureAwait(false);

                if (IsTransientStatusCode(response.StatusCode))
                {
                    circuitBreaker.RecordFailure();
                    verdictRecorded = true;
                    lastResponse?.Dispose();
                    lastResponse = response;

                    if (attempt > maxRetries)
                        return response;

                    var serverDelay = RetryAfterHelper.TryGetDelay(response, _timeProvider);
                    if (serverDelay is { } requestedDelay)
                    {
                        var maxServerDelay = TimeSpan.FromMilliseconds(options.MaxDelayMilliseconds);
                        if (requestedDelay > maxServerDelay)
                        {
                            _logger.LogWarning(
                                "Upstream requested Retry-After of {RetryAfterSeconds}s, above the {MaxDelaySeconds}s cap; returning the response without retrying.",
                                requestedDelay.TotalSeconds, maxServerDelay.TotalSeconds);
                            return response;
                        }

                        await Task.Delay(requestedDelay, _timeProvider, cancellationToken).ConfigureAwait(false);
                        continue;
                    }

                    await DelayBeforeRetryAsync(options, attempt, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                circuitBreaker.RecordSuccess();
                verdictRecorded = true;
                return response;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // Per-attempt timeout fired, not the caller's own cancellation token.
                circuitBreaker.RecordFailure();
                verdictRecorded = true;
                lastException = new TimeoutException(
                    $"Attempt {attempt} to {request.RequestUri} exceeded the per-attempt timeout of {options.PerAttemptTimeoutSeconds}s.");

                if (attempt > maxRetries)
                    break;

                _logger.LogWarning(
                    "Attempt {Attempt} to {RequestUri} timed out after {TimeoutSeconds}s; retrying.",
                    attempt, request.RequestUri, options.PerAttemptTimeoutSeconds);

                await DelayBeforeRetryAsync(options, attempt, cancellationToken).ConfigureAwait(false);
            }
            catch (HttpRequestException ex)
            {
                circuitBreaker.RecordFailure();
                verdictRecorded = true;
                lastException = ex;

                if (attempt > maxRetries)
                    break;

                _logger.LogWarning(
                    ex,
                    "Attempt {Attempt} to {RequestUri} failed transiently; retrying.",
                    attempt, request.RequestUri);

                await DelayBeforeRetryAsync(options, attempt, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                // A half-open probe that ended without a verdict (caller cancelled, or an unexpected
                // exception) must free the probe slot, otherwise the circuit would stay blocked.
                if (isProbe && !verdictRecorded)
                    circuitBreaker.ReleaseProbe();
            }
        }

        if (lastResponse is not null)
            return lastResponse;

        throw new HttpRequestException(
            $"Request to {request.RequestUri} failed after {attempt} attempt(s).",
            lastException);
    }

    /// <summary>
    /// Determines whether a request may be retried: its method is idempotent, or the caller opted in
    /// through <see cref="ResilienceRequestOptions.AllowRetry"/>.
    /// </summary>
    private static bool IsRetryAllowed(HttpRequestMessage request)
    {
        if (request.Options.TryGetValue(ResilienceRequestOptions.AllowRetry, out var allowRetry) && allowRetry)
            return true;

        return request.Method == HttpMethod.Get
            || request.Method == HttpMethod.Head
            || request.Method == HttpMethod.Options
            || request.Method == HttpMethod.Put
            || request.Method == HttpMethod.Delete
            || request.Method == HttpMethod.Trace;
    }

    /// <summary>
    /// Determines whether the given status code should be treated as a transient failure
    /// worth retrying (server errors, request timeout, and too many requests).
    /// </summary>
    private static bool IsTransientStatusCode(HttpStatusCode statusCode) =>
        statusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests
            || (int)statusCode >= 500;

    /// <summary>
    /// Computes an exponential backoff delay with full jitter and waits before the next attempt.
    /// </summary>
    private Task DelayBeforeRetryAsync(ResilienceOptions options, int attempt, CancellationToken cancellationToken)
    {
        var exponential = options.BaseDelayMilliseconds * Math.Pow(2, attempt - 1);
        var capped = Math.Min(exponential, options.MaxDelayMilliseconds);
        var jittered = Random.Shared.NextDouble() * capped;
        return Task.Delay(TimeSpan.FromMilliseconds(jittered), _timeProvider, cancellationToken);
    }

    /// <summary>
    /// Clones a request message so it can be safely re-sent on retry, since
    /// <see cref="HttpRequestMessage"/> instances cannot be reused after being sent.
    /// </summary>
    private static async Task<HttpRequestMessage> CloneRequestAsync(HttpRequestMessage request)
    {
        var clone = new HttpRequestMessage(request.Method, request.RequestUri)
        {
            Version = request.Version
        };

        if (request.Content is not null)
        {
            var buffer = await request.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
            var content = new ByteArrayContent(buffer);
            foreach (var header in request.Content.Headers)
                content.Headers.TryAddWithoutValidation(header.Key, header.Value);

            clone.Content = content;
        }

        foreach (var header in request.Headers)
            clone.Headers.TryAddWithoutValidation(header.Key, header.Value);

        foreach (var option in request.Options)
            ((IDictionary<string, object?>)clone.Options)[option.Key] = option.Value;

        return clone;
    }
}
