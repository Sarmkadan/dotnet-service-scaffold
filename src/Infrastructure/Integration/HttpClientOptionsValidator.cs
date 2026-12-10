#nullable enable

using Microsoft.Extensions.Options;

namespace DotnetServiceScaffold.Infrastructure.Integration;

/// <summary>
/// Validator for <see cref="HttpClientOptions"/>.
/// </summary>
public class HttpClientOptionsValidator : IValidateOptions<HttpClientOptions>
{
    /// <summary>
    /// Validates the options.
    /// </summary>
    public ValidateOptionsResult Validate(string? name, HttpClientOptions options)
    {
        if (options is null)
        {
            return ValidateOptionsResult.Fail("HttpClientOptions cannot be null.");
        }

        if (options.TimeoutSeconds < 1 || options.TimeoutSeconds > 300)
        {
            return ValidateOptionsResult.Fail($"TimeoutSeconds must be between 1 and 300. Provided: {options.TimeoutSeconds}");
        }

        if (string.IsNullOrWhiteSpace(options.UserAgent))
        {
            return ValidateOptionsResult.Fail("UserAgent cannot be null, empty, or whitespace.");
        }

        if (options.MaxResponseContentBufferSize < 1024 || options.MaxResponseContentBufferSize > 100 * 1024 * 1024)
        {
            return ValidateOptionsResult.Fail($"MaxResponseContentBufferSize must be between 1024 bytes (1 KB) and 104857600 bytes (100 MB). Provided: {options.MaxResponseContentBufferSize}");
        }

        if (options.MaxConnectionsPerServer < 1 || options.MaxConnectionsPerServer > 1000)
        {
            return ValidateOptionsResult.Fail($"MaxConnectionsPerServer must be between 1 and 1000. Provided: {options.MaxConnectionsPerServer}");
        }

        return ValidateOptionsResult.Success;
    }
}
