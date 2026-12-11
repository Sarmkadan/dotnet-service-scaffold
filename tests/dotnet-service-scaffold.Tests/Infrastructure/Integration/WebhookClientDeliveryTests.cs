#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DotnetServiceScaffold.Domain.Models;
using DotnetServiceScaffold.Infrastructure.Data;
using DotnetServiceScaffold.Infrastructure.Integration;
using DotnetServiceScaffold.Infrastructure.Metrics;
using DotnetServiceScaffold.Tests.Infrastructure.Http;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NSubstitute;

namespace DotnetServiceScaffold.Tests.Infrastructure.Integration;

/// <summary>
/// Unit tests for <see cref="WebhookClient"/> delivery, retry, HMAC signing, dead-letter persistence and replay.
/// Retry backoff uses the fixed <see cref="WebhookClientConstants.InitialRetryDelayMs"/>, so tests that reach
/// the backoff phase spend roughly three seconds in delays.
/// </summary>
public class WebhookClientDeliveryTests : IDisposable, IWebhookClientDeliveryTests
{
    private const string TestWebhookUrl = "https://hooks.example.com/receive";
    private const string TestPayloadJson = "{\"Event\":\"order.created\",\"Id\":42}";
    private const string TestSecret = "test-webhook-secret";
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 0, 0, 0, TimeSpan.Zero);

    private static readonly object TestPayload = new { Event = "order.created", Id = 42 };

    private readonly SqliteConnection _connection;
    private readonly ServiceScaffoldDbContext _dbContext;
    private readonly StubHttpMessageHandler _handler = new();
    private readonly FakeMetricsService _metrics = new();
    private readonly HttpClient _httpClient;
    private readonly WebhookClient _client;
    private bool _disposed;

    public WebhookClientDeliveryTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        _dbContext = new ServiceScaffoldDbContext(
            new DbContextOptionsBuilder<ServiceScaffoldDbContext>().UseSqlite(_connection).Options,
            Substitute.For<ILogger<ServiceScaffoldDbContext>>());
        _dbContext.Database.EnsureCreated();

        _httpClient = new HttpClient(_handler);
        _client = new WebhookClient(
            _httpClient,
            Substitute.For<ILogger<WebhookClient>>(),
            _dbContext,
            _metrics);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _httpClient.Dispose();
        _dbContext.Dispose();
        _connection.Dispose();
        _disposed = true;
    }

    [Fact]
    public async Task DeliverAsync_FirstAttemptSucceeds_ReturnsDeliveredWithSingleAttempt()
    {
        // Arrange
        _handler.Enqueue(HttpStatusCode.OK);

        // Act
        var result = await _client.DeliverAsync(TestWebhookUrl, TestPayload);

        // Assert
        result.Delivered.Should().BeTrue();
        result.StatusCode.Should().Be(200);
        result.AttemptCount.Should().Be(1);
        result.Attempts.Should().ContainSingle().Which.AttemptNumber.Should().Be(1);
        result.Cancelled.Should().BeFalse();
        _handler.Requests.Should().HaveCount(1);
        (await DeadLettersAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task DeliverAsync_TransientFailuresThenSuccess_RetriesUntilDelivered()
    {
        // Arrange
        _handler.Enqueue(HttpStatusCode.ServiceUnavailable);
        _handler.Enqueue(HttpStatusCode.ServiceUnavailable);
        _handler.Enqueue(HttpStatusCode.OK);

        // Act
        var result = await _client.DeliverAsync(TestWebhookUrl, TestPayload);

        // Assert
        result.Delivered.Should().BeTrue();
        result.StatusCode.Should().Be(200);
        result.AttemptCount.Should().Be(3);
        result.Attempts.Select(a => a.AttemptNumber).Should().Equal(1, 2, 3);
        result.Attempts.Select(a => a.StatusCode).Should().Equal(503, 503, 200);
        _handler.Requests.Should().HaveCount(3);
        (await DeadLettersAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task DeliverAsync_NonRetryableStatus_DeadLetteredAfterSingleAttempt()
    {
        // Arrange
        _handler.Enqueue(HttpStatusCode.BadRequest);

        // Act
        var result = await _client.DeliverAsync(TestWebhookUrl, TestPayload);

        // Assert
        result.Delivered.Should().BeFalse();
        result.StatusCode.Should().Be(400);
        result.AttemptCount.Should().Be(1);
        _handler.Requests.Should().HaveCount(1);

        var deadLetter = (await DeadLettersAsync()).Should().ContainSingle().Subject;
        deadLetter.AttemptCount.Should().Be(1);
        deadLetter.LastStatusCode.Should().Be(400);
        deadLetter.IsResolved.Should().BeFalse();
    }

    [Fact]
    public async Task DeliverAsync_RetriesExhausted_PersistsDeadLetterWithAllAttempts()
    {
        // Arrange
        for (var i = 0; i < WebhookClientConstants.MaxRetries; i++)
        {
            _handler.Enqueue(HttpStatusCode.ServiceUnavailable);
        }

        // Act
        var result = await _client.DeliverAsync(TestWebhookUrl, TestPayload);

        // Assert
        result.Delivered.Should().BeFalse();
        result.AttemptCount.Should().Be(WebhookClientConstants.MaxRetries);
        _handler.Requests.Should().HaveCount(WebhookClientConstants.MaxRetries);

        var deadLetter = (await DeadLettersAsync()).Should().ContainSingle().Subject;
        deadLetter.AttemptCount.Should().Be(WebhookClientConstants.MaxRetries);
        deadLetter.LastStatusCode.Should().Be(503);

        var history = JsonSerializer.Deserialize<List<WebhookAttemptRecord>>(deadLetter.AttemptHistoryJson)!;
        history.Select(a => a.AttemptNumber).Should().Equal(Enumerable.Range(1, WebhookClientConstants.MaxRetries));
        history.Should().OnlyContain(a => a.StatusCode == 503);
    }

    /// <summary>
    /// Verifies that a 429 with a delta-seconds Retry-After is retried after that delay instead of the fixed backoff.
    /// </summary>
    [Fact]
    public async Task DeliverAsync_TooManyRequestsWithRetryAfterDelta_RetriesAfterServerRequestedDelay()
    {
        // Arrange
        var timeProvider = new RecordingTimeProvider(Now);
        var client = CreateClient(timeProvider);
        _handler.Enqueue((_, _) => Task.FromResult(ResponseWithRetryAfter(HttpStatusCode.TooManyRequests, "7")));
        _handler.Enqueue((_, _) => Task.FromResult(ResponseWithRetryAfter(HttpStatusCode.TooManyRequests, "7")));
        _handler.Enqueue(HttpStatusCode.OK);

        // Act
        var result = await client.DeliverAsync(TestWebhookUrl, TestPayload);

        // Assert
        result.Delivered.Should().BeTrue();
        result.AttemptCount.Should().Be(3);
        timeProvider.Delays.Should().Equal(TimeSpan.FromSeconds(7), TimeSpan.FromSeconds(7));
    }

    /// <summary>
    /// Verifies that a 503 with an HTTP-date Retry-After is retried after the time remaining until that date.
    /// </summary>
    [Fact]
    public async Task DeliverAsync_ServiceUnavailableWithRetryAfterDate_RetriesAfterTimeRemainingUntilDate()
    {
        // Arrange
        var timeProvider = new RecordingTimeProvider(Now);
        var client = CreateClient(timeProvider);
        var retryAt = Now.AddSeconds(5).ToString("R");
        _handler.Enqueue((_, _) => Task.FromResult(ResponseWithRetryAfter(HttpStatusCode.ServiceUnavailable, retryAt)));
        _handler.Enqueue((_, _) => Task.FromResult(ResponseWithRetryAfter(HttpStatusCode.ServiceUnavailable, retryAt)));
        _handler.Enqueue(HttpStatusCode.OK);

        // Act
        var result = await client.DeliverAsync(TestWebhookUrl, TestPayload);

        // Assert
        result.Delivered.Should().BeTrue();
        result.AttemptCount.Should().Be(3);
        timeProvider.Delays.Should().Equal(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
    }

    /// <summary>
    /// Verifies that a Retry-After longer than the webhook cap ends delivery without waiting, and dead-letters the payload.
    /// </summary>
    [Fact]
    public async Task DeliverAsync_RetryAfterAboveCap_StopsRetryingAndDeadLetters()
    {
        // Arrange
        var timeProvider = new RecordingTimeProvider(Now);
        var client = CreateClient(timeProvider);
        var aboveCapSeconds = (WebhookClientConstants.MaxRetryAfterDelayMs / 1000) + 1;
        _handler.Enqueue((_, _) => Task.FromResult(ResponseWithRetryAfter(HttpStatusCode.TooManyRequests, aboveCapSeconds.ToString())));

        // Act
        var result = await client.DeliverAsync(TestWebhookUrl, TestPayload);

        // Assert
        result.Delivered.Should().BeFalse();
        result.StatusCode.Should().Be(429);
        result.AttemptCount.Should().Be(1);
        timeProvider.Delays.Should().BeEmpty();
        (await DeadLettersAsync()).Should().ContainSingle().Which.LastStatusCode.Should().Be(429);
    }

    [Fact]
    public async Task DeliverAsync_CallerCancelled_ReturnsCancelledAndPersistsNothing()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        _handler.Enqueue((_, cancellationToken) =>
        {
            cts.Cancel();
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });

        // Act
        var result = await _client.DeliverAsync(TestWebhookUrl, TestPayload, cancellationToken: cts.Token);

        // Assert
        result.Cancelled.Should().BeTrue();
        result.Delivered.Should().BeFalse();
        result.Attempts.Should().ContainSingle();
        _handler.Requests.Should().HaveCount(1);
        (await DeadLettersAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task DeliverAsync_SecretProvided_SignsTimestampWebhookIdAndBodyWithHmacSha256()
    {
        // Arrange
        var client = CreateClient(new RecordingTimeProvider(Now));
        _handler.Enqueue(HttpStatusCode.OK);

        // Act
        var result = await client.DeliverAsync(TestWebhookUrl, TestPayload, webhookSecret: TestSecret);

        // Assert
        result.Delivered.Should().BeTrue();
        var request = _handler.Requests.Should().ContainSingle().Subject;
        request.Body.Should().Equal(Encoding.UTF8.GetBytes(TestPayloadJson));

        var timestamp = request.Headers[WebhookClientConstants.TimestampHeaderName];
        timestamp.Should().Be(Now.ToUnixTimeSeconds().ToString());

        var signedContent = $"{timestamp}.{request.Headers[WebhookClientConstants.WebhookIdHeader]}.{TestPayloadJson}";
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(TestSecret));
        var expectedSignature = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(signedContent)));
        request.Headers[WebhookClientConstants.SignatureHeaderName].Should().Be($"HMAC-SHA256={expectedSignature}");
    }

    [Fact]
    public async Task WebhookSignature_SignedDelivery_VerifiesWithSameSecretAndRejectsWrongSecret()
    {
        // Arrange
        var request = await DeliverSignedAsync(DateTimeOffset.UtcNow);
        var body = Encoding.UTF8.GetString(request.Body);

        // Act
        var verified = WebhookSignature.Verify(body, request.Headers, TestSecret, TimeSpan.FromMinutes(5));
        var verifiedWithWrongSecret = WebhookSignature.Verify(body, request.Headers, "another-secret", TimeSpan.FromMinutes(5));

        // Assert
        verified.Should().BeTrue();
        verifiedWithWrongSecret.Should().BeFalse();
    }

    [Fact]
    public async Task WebhookSignature_TamperedBody_Fails()
    {
        // Arrange
        var request = await DeliverSignedAsync(DateTimeOffset.UtcNow);
        var tamperedBody = TestPayloadJson.Replace("42", "43", StringComparison.Ordinal);

        // Act
        var verified = WebhookSignature.Verify(tamperedBody, request.Headers, TestSecret, TimeSpan.FromMinutes(5));

        // Assert
        verified.Should().BeFalse();
    }

    [Fact]
    public async Task WebhookSignature_StaleTimestamp_FailsOutsideToleranceOnly()
    {
        // Arrange
        var request = await DeliverSignedAsync(DateTimeOffset.UtcNow.AddMinutes(-10));
        var body = Encoding.UTF8.GetString(request.Body);

        // Act
        var withinTolerance = WebhookSignature.Verify(body, request.Headers, TestSecret, TimeSpan.FromMinutes(15));
        var outsideTolerance = WebhookSignature.Verify(body, request.Headers, TestSecret, TimeSpan.FromMinutes(5));

        // Assert
        withinTolerance.Should().BeTrue();
        outsideTolerance.Should().BeFalse();
    }

    private async Task<CapturedRequest> DeliverSignedAsync(DateTimeOffset sentAt)
    {
        var client = CreateClient(new RecordingTimeProvider(sentAt));
        _handler.Enqueue(HttpStatusCode.OK);

        var result = await client.DeliverAsync(TestWebhookUrl, TestPayload, webhookSecret: TestSecret);

        result.Delivered.Should().BeTrue();
        return _handler.Requests.Should().ContainSingle().Subject;
    }

    [Fact]
    public async Task ReplayDeadLetterAsync_Succeeds_ContinuesNumberingAndResolves()
    {
        // Arrange
        var deadLetter = new WebhookDeadLetter
        {
            Id = Guid.NewGuid(),
            WebhookId = "replay-webhook-id",
            WebhookUrl = TestWebhookUrl,
            PayloadJson = TestPayloadJson,
            EventType = "order.created",
            AttemptCount = 3,
            AttemptHistoryJson = "[]",
        };
        _dbContext.WebhookDeadLetters.Add(deadLetter);
        await _dbContext.SaveChangesAsync();
        _handler.Enqueue(HttpStatusCode.OK);

        // Act
        var replayed = await _client.ReplayDeadLetterAsync(deadLetter.Id);

        // Assert
        replayed.Should().BeTrue();
        var stored = await _dbContext.WebhookDeadLetters.AsNoTracking().SingleAsync(d => d.Id == deadLetter.Id);
        stored.IsResolved.Should().BeTrue();
        stored.ResolvedAt.Should().NotBeNull();

        _metrics.Counters
            .Where(c => c.Name == WebhookClientConstants.WebhookDeliveryAttemptsMetric)
            .Select(c => c.Tags![WebhookClientConstants.MetricTagAttempt])
            .Should().Equal((deadLetter.AttemptCount + 1).ToString());
    }

    [Fact]
    public async Task ReplayDeadLetterAsync_AlreadyResolved_ThrowsInvalidOperationException()
    {
        // Arrange
        var deadLetter = new WebhookDeadLetter
        {
            Id = Guid.NewGuid(),
            WebhookId = "resolved-webhook-id",
            WebhookUrl = TestWebhookUrl,
            PayloadJson = TestPayloadJson,
            AttemptCount = 1,
            AttemptHistoryJson = "[]",
            IsResolved = true,
            ResolvedAt = DateTime.UtcNow,
        };
        _dbContext.WebhookDeadLetters.Add(deadLetter);
        await _dbContext.SaveChangesAsync();

        // Act
        Func<Task> act = () => _client.ReplayDeadLetterAsync(deadLetter.Id);

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>();
        _handler.Requests.Should().BeEmpty();
    }

    [Theory]
    [InlineData("ftp://hooks.example.com/receive")]
    [InlineData("http://localhost/hook")]
    [InlineData("http://10.0.0.5/hook")]
    [InlineData("http://169.254.169.254/latest/meta-data")]
    [InlineData("http://foo.internal/hook")]
    public async Task ValidateWebhookUrl_UnsafeOrUnsupportedUrl_ThrowsArgumentException(string webhookUrl)
    {
        // Arrange: ValidateWebhookUrl is private, so it is exercised through DeliverAsync, which runs it before any request.

        // Act
        Func<Task> act = () => _client.DeliverAsync(webhookUrl, TestPayload);

        // Assert
        await act.Should().ThrowAsync<ArgumentException>();
        _handler.Requests.Should().BeEmpty();
    }

    private Task<List<WebhookDeadLetter>> DeadLettersAsync() =>
        _dbContext.WebhookDeadLetters.AsNoTracking().ToListAsync();

    private WebhookClient CreateClient(TimeProvider timeProvider) =>
        new(_httpClient, Substitute.For<ILogger<WebhookClient>>(), _dbContext, _metrics, timeProvider);

    private static HttpResponseMessage ResponseWithRetryAfter(HttpStatusCode statusCode, string retryAfter)
    {
        var response = new HttpResponseMessage(statusCode);
        response.Headers.TryAddWithoutValidation("Retry-After", retryAfter);
        return response;
    }

    /// <summary>
    /// Records every request body and content header and replays queued responses in order.
    /// </summary>
    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Queue<Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>> _responses = new();

        public List<CapturedRequest> Requests { get; } = [];

        public void Enqueue(HttpStatusCode statusCode) =>
            _responses.Enqueue((_, _) => Task.FromResult(new HttpResponseMessage(statusCode)));

        public void Enqueue(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) =>
            _responses.Enqueue(respond);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? Array.Empty<byte>()
                : await request.Content.ReadAsByteArrayAsync(cancellationToken);

            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (request.Content is not null)
            {
                foreach (var header in request.Content.Headers)
                {
                    headers[header.Key] = string.Join(", ", header.Value);
                }
            }

            Requests.Add(new CapturedRequest(body, headers));

            if (_responses.Count == 0)
            {
                throw new InvalidOperationException("No stubbed response is queued for this request.");
            }

            return await _responses.Dequeue()(request, cancellationToken);
        }
    }

    private sealed record CapturedRequest(byte[] Body, IReadOnlyDictionary<string, string> Headers);

    /// <summary>
    /// In-memory <see cref="IMetricsService"/> that records counter increments and their tags.
    /// </summary>
    private sealed class FakeMetricsService : IMetricsService
    {
        public List<(string Name, IDictionary<string, string>? Tags)> Counters { get; } = [];

        public void IncrementCounter(string metricName, long value = 1, IDictionary<string, string>? tags = null) =>
            Counters.Add((metricName, tags is null ? null : new Dictionary<string, string>(tags)));

        public void RecordGauge(string metricName, double value, IDictionary<string, string>? tags = null)
        {
        }

        public void RecordTiming(string metricName, long elapsedMs, IDictionary<string, string>? tags = null)
        {
        }

        public Task<T> MeasureAsync<T>(string metricName, Func<Task<T>> operation, IDictionary<string, string>? tags = null, CancellationToken cancellationToken = default) =>
            operation();

        public void RecordHistogram(string metricName, double value, double[] buckets, IDictionary<string, string>? tags = null)
        {
        }

        public Task<Dictionary<string, object>> GetMetricsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new Dictionary<string, object>());

        public Task ResetAsync(CancellationToken cancellationToken = default)
        {
            Counters.Clear();
            return Task.CompletedTask;
        }
    }
}
