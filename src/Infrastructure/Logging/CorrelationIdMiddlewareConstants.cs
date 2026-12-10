#nullable enable

namespace DotnetServiceScaffold.Infrastructure.Logging;

/// <summary>
/// Constants for CorrelationIdMiddleware to avoid magic strings.
/// </summary>
internal static class CorrelationIdMiddlewareConstants
{
    /// <summary>
    /// Default correlation ID header name.
    /// </summary>
    public const string DefaultCorrelationIdHeader = "X-Correlation-Id";

    /// <summary>
    /// Maximum length, in characters, of an inbound correlation ID accepted from a request header.
    /// </summary>
    public const int MaxCorrelationIdLength = 128;

    /// <summary>
    /// Non-alphanumeric characters allowed in an inbound correlation ID, in addition to ASCII letters and digits.
    /// </summary>
    public const string AllowedSpecialCharacters = "-_.:";

    /// <summary>
    /// Format string for W3C traceparent header.
    /// </summary>
    public const string TraceParentFormatW3C = "00-{0:D32}-{1:D16}-00";

    /// <summary>
    /// Format string for legacy traceparent header.
    /// </summary>
    public const string TraceParentFormatLegacy = "00-{0:D32}-{1:D16}-01";
}