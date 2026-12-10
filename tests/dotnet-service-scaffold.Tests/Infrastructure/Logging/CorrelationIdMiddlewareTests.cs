#nullable enable

// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using DotnetServiceScaffold.Infrastructure.Logging;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using Moq;
using FluentAssertions;
using Xunit;

/// <summary>
/// Tests for the CorrelationIdMiddleware class.
/// </summary>
public class CorrelationIdMiddlewareTests
{
    private const string HeaderName = "X-Correlation-Id";
    private const string GeneratedId = "generated-correlation-id";
    private const string ValidId = "req-2026.12_10:abc-123";

    /// <summary>
    /// Verifies that a valid inbound correlation ID is stored in the log context and echoed in the response.
    /// </summary>
    [Fact]
    public async Task InvokeAsync_ShouldPropagateValidId_WhenHeaderIsValid()
    {
        // Arrange
        var logContext = new Mock<ILogContextService>();

        // Act
        var context = await InvokeMiddlewareAsync(new StringValues(ValidId), logContext);

        // Assert
        context.Response.Headers[HeaderName].ToString().Should().Be(ValidId);
        logContext.VerifySet(x => x.CorrelationId = ValidId, Times.Once);
    }

    /// <summary>
    /// Verifies that an inbound correlation ID longer than the maximum length is replaced with a generated one.
    /// </summary>
    [Fact]
    public async Task InvokeAsync_ShouldReplaceId_WhenHeaderIsLongerThanMaximumLength()
    {
        // Arrange
        var overLongId = new string('a', CorrelationIdMiddlewareConstants.MaxCorrelationIdLength + 1);
        var logContext = CreateLogContextMock();

        // Act
        var context = await InvokeMiddlewareAsync(new StringValues(overLongId), logContext);

        // Assert
        context.Response.Headers[HeaderName].ToString().Should().Be(GeneratedId);
        logContext.VerifySet(x => x.CorrelationId = It.IsAny<string?>(), Times.Never);
    }

    /// <summary>
    /// Verifies that an inbound correlation ID containing a newline is replaced with a generated one.
    /// </summary>
    [Fact]
    public async Task InvokeAsync_ShouldReplaceId_WhenHeaderContainsNewline()
    {
        // Arrange
        var logContext = CreateLogContextMock();

        // Act
        var context = await InvokeMiddlewareAsync(new StringValues("req-1\nFORGED LOG LINE"), logContext);

        // Assert
        context.Response.Headers[HeaderName].ToString().Should().Be(GeneratedId);
        logContext.VerifySet(x => x.CorrelationId = It.IsAny<string?>(), Times.Never);
    }

    /// <summary>
    /// Verifies that a header sent as multiple values is replaced with a generated correlation ID.
    /// </summary>
    [Fact]
    public async Task InvokeAsync_ShouldReplaceId_WhenHeaderHasMultipleValues()
    {
        // Arrange
        var logContext = CreateLogContextMock();

        // Act
        var context = await InvokeMiddlewareAsync(new StringValues(new[] { "req-1", "req-2" }), logContext);

        // Assert
        context.Response.Headers[HeaderName].ToString().Should().Be(GeneratedId);
        logContext.VerifySet(x => x.CorrelationId = It.IsAny<string?>(), Times.Never);
    }

    /// <summary>
    /// Verifies that a single comma-joined header value is replaced with a generated correlation ID.
    /// </summary>
    [Fact]
    public async Task InvokeAsync_ShouldReplaceId_WhenHeaderIsCommaJoined()
    {
        // Arrange
        var logContext = CreateLogContextMock();

        // Act
        var context = await InvokeMiddlewareAsync(new StringValues("req-1, req-2"), logContext);

        // Assert
        context.Response.Headers[HeaderName].ToString().Should().Be(GeneratedId);
        logContext.VerifySet(x => x.CorrelationId = It.IsAny<string?>(), Times.Never);
    }

    /// <summary>
    /// Runs the middleware with the given inbound header values and returns the resulting HTTP context.
    /// Response <c>OnStarting</c> callbacks are fired after the middleware completes, as the server would do.
    /// </summary>
    /// <param name="headerValues">Values of the correlation ID header sent by the client.</param>
    /// <param name="logContext">Mock of the log context service the middleware writes to.</param>
    /// <returns>The HTTP context after the middleware has completed.</returns>
    private static async Task<DefaultHttpContext> InvokeMiddlewareAsync(
        StringValues headerValues,
        Mock<ILogContextService> logContext)
    {
        var options = Options.Create(new StructuredLoggingOptions());
        var middleware = new CorrelationIdMiddleware(_ => Task.CompletedTask, options);
        var responseFeature = new StartingCallbackResponseFeature();
        var features = new FeatureCollection();
        features.Set<IHttpRequestFeature>(new HttpRequestFeature());
        features.Set<IHttpResponseFeature>(responseFeature);
        var context = new DefaultHttpContext(features);
        context.Request.Headers[HeaderName] = headerValues;

        await middleware.InvokeAsync(context, logContext.Object);
        await responseFeature.FireOnStartingAsync();

        return context;
    }

    /// <summary>
    /// Creates a log context mock whose <see cref="ILogContextService.InitializeCorrelationId"/> returns a known generated ID.
    /// </summary>
    /// <returns>The configured log context mock.</returns>
    private static Mock<ILogContextService> CreateLogContextMock()
    {
        var logContext = new Mock<ILogContextService>();
        logContext.Setup(x => x.InitializeCorrelationId()).Returns(GeneratedId);
        return logContext;
    }

    /// <summary>
    /// Response feature that records <c>OnStarting</c> callbacks so the test can fire them,
    /// since <see cref="DefaultHttpContext"/> does not run them on its own.
    /// </summary>
    private sealed class StartingCallbackResponseFeature : IHttpResponseFeature
    {
        private readonly IHttpResponseFeature _inner = new HttpResponseFeature();
        private readonly List<(Func<object, Task> Callback, object State)> _onStarting = new();

        public int StatusCode
        {
            get => _inner.StatusCode;
            set => _inner.StatusCode = value;
        }

        public string? ReasonPhrase
        {
            get => _inner.ReasonPhrase;
            set => _inner.ReasonPhrase = value;
        }

        public IHeaderDictionary Headers
        {
            get => _inner.Headers;
            set => _inner.Headers = value;
        }

#pragma warning disable CS0618 // IHttpResponseFeature.Body is obsolete but still part of the contract.
        public Stream Body
        {
            get => _inner.Body;
            set => _inner.Body = value;
        }
#pragma warning restore CS0618

        public bool HasStarted => _inner.HasStarted;

        public void OnStarting(Func<object, Task> callback, object state)
        {
            _onStarting.Add((callback, state));
        }

        public void OnCompleted(Func<object, Task> callback, object state)
        {
            _inner.OnCompleted(callback, state);
        }

        /// <summary>
        /// Runs every registered <c>OnStarting</c> callback once, as the server does when the response starts.
        /// </summary>
        /// <returns>A task that completes when all callbacks have finished.</returns>
        public async Task FireOnStartingAsync()
        {
            foreach (var (callback, state) in _onStarting)
            {
                await callback(state);
            }
        }
    }
}
