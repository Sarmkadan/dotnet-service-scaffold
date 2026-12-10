#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using DotnetServiceScaffold.Domain.Models;

namespace DotnetServiceScaffold.Application.Services;

/// <summary>
/// Service interface for configuration management and application settings.
/// Provides access to typed and untyped configuration values for services.
/// </summary>
public interface IConfigurationService
{
    /// <summary>
    /// Retrieves a configuration value by key, optionally scoped to a specific service.
    /// </summary>
    /// <param name="key">The configuration key to look up.</param>
    /// <param name="serviceId">An optional service identifier to scope the configuration lookup.</param>
    /// <returns>The configuration value, or null if not found.</returns>
    Task<ServiceConfiguration?> GetConfigurationAsync(string key, Guid? serviceId = null);

    /// <summary>
    /// Retrieves all configuration values stored in the system.
    /// </summary>
    /// <returns>An enumerable of all service configuration entries.</returns>
    Task<IEnumerable<ServiceConfiguration>> GetAllConfigurationsAsync();

    /// <summary>
    /// Retrieves configuration values scoped to a specific service identifier.
    /// </summary>
    /// <param name="serviceId">The service identifier to filter configurations by.</param>
    /// <returns>An enumerable of configuration entries for the specified service.</returns>
    Task<IEnumerable<ServiceConfiguration>> GetServiceConfigurationsAsync(Guid serviceId);

    /// <summary>
    /// Sets a configuration value keyed by the specified string key.
    /// </summary>
    /// <param name="key">The configuration key to set. Must not be null or empty.</param>
    /// <param name="value">The configuration value to store.</param>
    /// <param name="configType">An optional type classification for the configuration value.</param>
    /// <param name="serviceId">An optional service identifier to scope the configuration.</param>
    /// <param name="description">An optional human-readable description of the configuration.</param>
    /// <returns>The updated or newly created service configuration.</returns>
    Task<ServiceConfiguration> SetConfigurationAsync(
        string key,
        string value,
        string? configType = null,
        Guid? serviceId = null,
        string? description = null);

    /// <summary>
    /// Deletes a configuration entry identified by key, optionally scoped to a service.
    /// </summary>
    /// <param name="key">The configuration key to delete. Must not be null or empty.</param>
    /// <param name="serviceId">An optional service identifier to scope the deletion.</param>
    /// <returns>The number of configuration entries deleted (typically 0 or 1).</returns>
    Task DeleteConfigurationAsync(string key, Guid? serviceId = null);

    /// <summary>
    /// Retrieves a configuration value as an integer, with an optional default.
    /// </summary>
    /// <param name="key">The configuration key to look up.</param>
    /// <param name="defaultValue">The default value to return if the key is not found or parsing fails.</param>
    /// <returns>The integer configuration value, or the default if not found.</returns>
    Task<int> GetConfigIntAsync(string key, int defaultValue = 0);

    /// <summary>
    /// Retrieves a configuration value as a boolean, with an optional default.
    /// </summary>
    /// <param name="key">The configuration key to look up.</param>
    /// <param name="defaultValue">The default value to return if the key is not found or parsing fails.</param>
    /// <returns>The boolean configuration value, or the default if not found.</returns>
    Task<bool> GetConfigBoolAsync(string key, bool defaultValue = false);

    /// <summary>
    /// Retrieves a configuration value as a string, with an optional default.
    /// </summary>
    /// <param name="key">The configuration key to look up.</param>
    /// <param name="defaultValue">The default value to return if the key is not found.</param>
    /// <returns>The string configuration value, or the default if not found.</returns>
    Task<string> GetConfigStringAsync(string key, string defaultValue = "");

    /// <summary>
    /// Retrieves a configuration value as a TimeSpan, with an optional default.
    /// </summary>
    /// <param name="key">The configuration key to look up.</param>
    /// <param name="defaultValue">The default TimeSpan to return if the key is not found. If null and the key is not found, returns TimeSpan.Zero.</param>
    /// <returns>The TimeSpan configuration value, or the default if not found.</returns>
    Task<TimeSpan> GetConfigTimeSpanAsync(string key, TimeSpan? defaultValue = null);
}
