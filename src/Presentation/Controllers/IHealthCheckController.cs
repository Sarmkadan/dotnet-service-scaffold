#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using Microsoft.AspNetCore.Mvc;

namespace DotnetServiceScaffold.Presentation.Controllers;

/// <summary>
/// Interface for HealthCheckController operations.
/// </summary>
public interface IHealthCheckController
{
    /// <summary>
    /// Checks the health of a specific service.
    /// </summary>
    /// <param name="serviceId">The ID of the service to check.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the IActionResult.</returns>
    Task<IActionResult> CheckServiceHealth(Guid serviceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the health history of a specific service.
    /// </summary>
    /// <param name="serviceId">The ID of the service to get the health history for.</param>
    /// <param name="count">The number of health history entries to return. Must be a positive integer.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the IActionResult.</returns>
    Task<IActionResult> GetHealthHistory(Guid serviceId, int count = 20, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the health status of a specific service.
    /// </summary>
    /// <param name="serviceId">The ID of the service to get the health status for.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the IActionResult.</returns>
    Task<IActionResult> GetHealthStatus(Guid serviceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the failed health checks for a specific service within a specified number of hours.
    /// </summary>
    /// <param name="serviceId">The ID of the service to get the failed health checks for.</param>
    /// <param name="hoursBack">The number of hours to look back for failed health checks. Must be a positive integer.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the IActionResult.</returns>
    Task<IActionResult> GetFailedChecks(Guid serviceId, int hoursBack = 24, CancellationToken cancellationToken = default);
}
