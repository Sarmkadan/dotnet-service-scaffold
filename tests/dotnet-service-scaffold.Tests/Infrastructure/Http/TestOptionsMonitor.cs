#nullable enable

using Microsoft.Extensions.Options;

namespace DotnetServiceScaffold.Tests.Infrastructure.Http;

/// <summary>
/// <see cref="IOptionsMonitor{TOptions}"/> that always returns the same instance and never raises change notifications.
/// </summary>
internal sealed class TestOptionsMonitor<TOptions> : IOptionsMonitor<TOptions>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="TestOptionsMonitor{TOptions}"/> class.
    /// </summary>
    /// <param name="value">The options value returned for every name.</param>
    public TestOptionsMonitor(TOptions value)
    {
        CurrentValue = value;
    }

    /// <inheritdoc />
    public TOptions CurrentValue { get; }

    /// <inheritdoc />
    public TOptions Get(string? name) => CurrentValue;

    /// <inheritdoc />
    public IDisposable? OnChange(Action<TOptions, string?> listener) => null;
}
