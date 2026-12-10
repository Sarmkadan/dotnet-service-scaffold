#nullable enable

using System.ComponentModel.DataAnnotations;

namespace DotnetServiceScaffold.Infrastructure.Integration;

/// <summary>
/// Options for configuring HttpClient instances.
/// </summary>
public class HttpClientOptions
{
    /// <summary>
    /// The default timeout in seconds for HTTP requests.
    /// </summary>
    [Range(1, 300)]
    public int TimeoutSeconds { get; set; } = 30;

    /// <summary>
    /// The User-Agent header value for HTTP requests.
    /// </summary>
    [Required]
    public string UserAgent { get; set; } = "DotnetServiceScaffold/1.0";

    /// <summary>
    /// The maximum response content buffer size in bytes.
    /// Prevents unbounded memory consumption from malicious or slow-drip responses.
    /// Default: 10 MB (10 * 1024 * 1024).
    /// </summary>
    [Range(1024, 100 * 1024 * 1024)]
    public long MaxResponseContentBufferSize { get; set; } = HttpClientFactoryConstants.DefaultMaxResponseContentBufferSize;

    /// <summary>
    /// The maximum number of concurrent connections per server.
    /// Limits concurrent connections to prevent resource exhaustion.
    /// Default: 100.
    /// </summary>
    [Range(1, 1000)]
    public int MaxConnectionsPerServer { get; set; } = HttpClientFactoryConstants.DefaultMaxConnectionsPerServer;

    /// <summary>
    /// Validates the options and throws if invalid.
    /// </summary>
    /// <exception cref="ArgumentException">Thrown when any option is invalid.</exception>
    public void EnsureValid()
    {
        if (TimeoutSeconds < 1 || TimeoutSeconds > 300)
        {
            throw new ArgumentException($"TimeoutSeconds must be between 1 and 300. Provided: {TimeoutSeconds}", nameof(TimeoutSeconds));
        }

        if (string.IsNullOrWhiteSpace(UserAgent))
        {
            throw new ArgumentException("UserAgent cannot be null, empty, or whitespace.", nameof(UserAgent));
        }

        if (MaxResponseContentBufferSize < 1024 || MaxResponseContentBufferSize > 100 * 1024 * 1024)
        {
            throw new ArgumentException($"MaxResponseContentBufferSize must be between 1024 bytes (1 KB) and 104857600 bytes (100 MB). Provided: {MaxResponseContentBufferSize}", nameof(MaxResponseContentBufferSize));
        }

        if (MaxConnectionsPerServer < 1 || MaxConnectionsPerServer > 1000)
        {
            throw new ArgumentException($"MaxConnectionsPerServer must be between 1 and 1000. Provided: {MaxConnectionsPerServer}", nameof(MaxConnectionsPerServer));
        }
    }
}
