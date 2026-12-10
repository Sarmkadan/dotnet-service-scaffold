#nullable enable

// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System.Diagnostics;
using Microsoft.Extensions.Options;

namespace DotnetServiceScaffold.Infrastructure.Logging;

/// <summary>
/// ASP.NET Core middleware that reads (or generates) a correlation ID for each
/// incoming request, stores it in <see cref="ILogContextService"/> with proper W3C trace context integration,
/// and echoes it back in the response header so clients and downstream services can correlate calls.
/// </summary>
public sealed class CorrelationIdMiddleware
{
    private readonly RequestDelegate _next;
    private readonly StructuredLoggingOptions _options;

    /// <summary>
    /// Initializes a new instance of the <see cref="CorrelationIdMiddleware"/> class.
    /// </summary>
    /// <param name="next">The next request delegate in the middleware pipeline.</param>
    /// <param name="options">The structured logging options used to configure correlation IDs.</param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="next"/> or <paramref name="options"/> is <see langword="null"/>.
    /// </exception>
    public CorrelationIdMiddleware(RequestDelegate next, IOptions<StructuredLoggingOptions> options)
    {
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(options);

        _next = next;
        _options = options.Value;
    }

    /// <summary>
    /// Processes the HTTP request by attaching a correlation ID to the log context.
    /// Integrates with W3C trace context if available.
    /// </summary>
    /// <param name="context">Current HTTP context.</param>
    /// <param name="logContext">Scoped logging context service.</param>
    /// <returns>A task that represents the asynchronous middleware operation.</returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="context"/> or <paramref name="logContext"/> is <see langword="null"/>.
    /// </exception>
    public async Task InvokeAsync(HttpContext context, ILogContextService logContext)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(logContext);

        var headerName = string.IsNullOrWhiteSpace(_options.CorrelationIdHeader)
            ? CorrelationIdMiddlewareConstants.DefaultCorrelationIdHeader
            : _options.CorrelationIdHeader;

        // Try to read correlation ID from header; invalid values are ignored
        var correlationId = TryGetValidCorrelationId(context.Request.Headers, headerName);

        // Initialize W3C trace context if available
        var activity = Activity.Current;
        if (activity is not null)
        {
            // Store Activity properties in the log context
            logContext.ActivityId = activity.Id;
            logContext.TraceParent = activity.IdFormat switch
            {
                ActivityIdFormat.W3C => string.Format(CorrelationIdMiddlewareConstants.TraceParentFormatW3C, activity.TraceId, activity.SpanId),
                _ => string.Format(CorrelationIdMiddlewareConstants.TraceParentFormatLegacy, activity.TraceId, activity.SpanId)
            };

            // If no correlation ID from header, use the W3C trace ID
            if (correlationId is null && activity.TraceId != default)
            {
                correlationId = activity.TraceId.ToHexString();
            }
        }

        // Initialize or ensure correlation ID is set
        if (correlationId is null)
        {
            correlationId = logContext.InitializeCorrelationId();
        }
        else
        {
            logContext.CorrelationId = correlationId;
        }

        // Add request context properties if enabled
        if (_options.EnrichWithRequestContext)
        {
            logContext.AddProperty("RequestPath", context.Request.Path.Value);
            logContext.AddProperty("RequestMethod", context.Request.Method);
        }

        // Set correlation ID in response header for downstream services
        context.Response.OnStarting(() =>
        {
            if (!context.Response.Headers.ContainsKey(headerName))
            {
                context.Response.Headers[headerName] = correlationId;
            }

            return Task.CompletedTask;
        });

        // Push properties to Serilog context for the duration of this request
        using (logContext.PushProperties())
        {
            await _next(context);
        }
    }

    /// <summary>
    /// Returns the inbound correlation ID only when the header carries exactly one value that is at most
    /// <see cref="CorrelationIdMiddlewareConstants.MaxCorrelationIdLength"/> characters long and contains only
    /// ASCII letters, digits and the characters listed in <see cref="CorrelationIdMiddlewareConstants.AllowedSpecialCharacters"/>.
    /// </summary>
    /// <param name="headers">Inbound request headers.</param>
    /// <param name="headerName">Name of the correlation ID header.</param>
    /// <returns>The header value when valid; otherwise <see langword="null"/>.</returns>
    private static string? TryGetValidCorrelationId(IHeaderDictionary headers, string headerName)
    {
        if (!headers.TryGetValue(headerName, out var headerValues) || headerValues.Count != 1)
        {
            return null;
        }

        var value = headerValues[0];
        if (string.IsNullOrEmpty(value) || value.Length > CorrelationIdMiddlewareConstants.MaxCorrelationIdLength)
        {
            return null;
        }

        foreach (var c in value)
        {
            if (!char.IsAsciiLetterOrDigit(c) &&
                CorrelationIdMiddlewareConstants.AllowedSpecialCharacters.IndexOf(c) < 0)
            {
                return null;
            }
        }

        return value;
    }
}
