#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// ===================================================================

using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace DotnetServiceScaffold.Infrastructure.HealthChecks;

/// <summary>
/// Base class for health checks that ensures consistent exception handling.
/// Prevents leakage of exception details into health check responses while
/// still logging the full exception details for diagnostics.
/// </summary>
/// <remarks>
/// <para>
/// Exception handling contract (applies to <see cref="CheckHealthAsync"/>):
/// </para>
/// <list type="bullet">
/// <item>
/// <description>
/// <see cref="OperationCanceledException"/> when the <c>cancellationToken</c> parameter is signaled:
/// re-thrown to allow the caller to observe cancellation.
/// </description>
/// </item>
/// <item>
/// <description>
/// <see cref="OperationCanceledException"/> from other sources (e.g., timeout):
/// logged as <see cref="LogLevel.Warning"/> and returns <see cref="HealthCheckResult.Degraded"/>.
/// </description>
/// </item>
/// <item>
/// <description>
/// Any other <see cref="Exception"/>: logged as <see cref="LogLevel.Error"/> and returns
/// <see cref="HealthCheckResult.Unhealthy"/> with a generic message. Exception details are never
/// exposed in the health check response.
/// </description>
/// </item>
/// </list>
/// <para>
/// Derived classes implement <see cref="CheckHealthInternalAsync"/> and should not catch exceptions;
/// the base class handles all exception-to-result mapping.
/// </para>
/// </remarks>
public abstract class SafeHealthCheckBase : IHealthCheck
{
    private readonly ILogger _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="SafeHealthCheckBase"/> class.
    /// </summary>
    /// <param name="logger">The logger to use for logging exception details.</param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="logger"/> is <see langword="null"/>.
    /// </exception>
    protected SafeHealthCheckBase(ILogger logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>
    /// Executes the health check logic with safe exception handling.
    /// </summary>
    /// <param name="context">The context in which the health check is performed.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the health check.</param>
    /// <returns>
    /// A task containing the health status. Never returns <see langword="null"/>.
    /// Returns <see cref="HealthCheckResult.Healthy"/>, <see cref="HealthCheckResult.Degraded"/>,
    /// or <see cref="HealthCheckResult.Unhealthy"/> based on the derived implementation and
    /// any exceptions caught per the class exception handling contract.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="context"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="OperationCanceledException">
    /// Re-thrown when <paramref name="cancellationToken"/> is signaled; not caught by this method.
    /// </exception>
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        try
        {
            return await CheckHealthInternalAsync(context, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Re-share cancellation tokens
            throw;
        }
        catch (OperationCanceledException ex)
        {
            _logger.LogWarning(ex, "Health check timed out.");
            return HealthCheckResult.Degraded("Health check timed out.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Health check failed.");
            return HealthCheckResult.Unhealthy("Health check failed.");
        }
    }

    /// <summary>
    /// Implements the actual health check logic. Derived classes must implement this method.
    /// </summary>
    /// <param name="context">The context in which the health check is performed.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the health check.</param>
    /// <returns>
    /// A task containing the health status. Should return <see cref="HealthCheckResult.Healthy"/>,
    /// <see cref="HealthCheckResult.Degraded"/>, or <see cref="HealthCheckResult.Unhealthy"/>.
    /// Exceptions thrown here are caught by <see cref="CheckHealthAsync"/> and mapped per the
    /// class exception handling contract: <see cref="OperationCanceledException"/> (non-cancellation)
    /// becomes <see cref="HealthCheckResult.Degraded"/>, all other exceptions become
    /// <see cref="HealthCheckResult.Unhealthy"/>.
    /// </returns>
    protected abstract Task<HealthCheckResult> CheckHealthInternalAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default);
}