#nullable enable

namespace DotnetServiceScaffold.Infrastructure.Http;

/// <summary>
/// Per-request switches read by <see cref="ResilientHttpMessageHandler"/>.
/// </summary>
public static class ResilienceRequestOptions
{
    /// <summary>
    /// Request option that allows <see cref="ResilientHttpMessageHandler"/> to retry a request whose method is
    /// not idempotent (for example POST or PATCH). Set it to <see langword="true"/> only when the server
    /// deduplicates the request, such as through an idempotency key; otherwise a retry can repeat side effects.
    /// Without this option, only GET, HEAD, OPTIONS, PUT, DELETE, and TRACE requests are retried.
    /// </summary>
    public static readonly HttpRequestOptionsKey<bool> AllowRetry = new("ResilienceAllowRetry");
}
