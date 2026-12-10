#nullable enable

using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;

namespace DotnetServiceScaffold.Presentation.Controllers;

/// <summary>
/// Contract for the health check endpoints.
/// </summary>
public interface IHealthCheckController
{
    /// <summary>Checks the health of a service.</summary>
    /// <param name="serviceId">The unique identifier of the service to check.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>An <see cref="IActionResult"/> containing the health check result.</returns>
    Task<IActionResult> CheckServiceHealth(Guid serviceId, CancellationToken cancellationToken = default);

    /// <summary>Gets the health history of a service.</summary>
    /// <param name="serviceId">The unique identifier of the service.</param>
    /// <param name="count">The number of health check results to retrieve.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>An <see cref="IActionResult"/> containing the health history.</returns>
    Task<IActionResult> GetHealthHistory(Guid serviceId, int count = 20, CancellationToken cancellationToken = default);

    /// <summary>Gets the health status of a service.</summary>
    /// <param name="serviceId">The unique identifier of the service.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>An <see cref="IActionResult"/> containing the health status.</returns>
    Task<IActionResult> GetHealthStatus(Guid serviceId, CancellationToken cancellationToken = default);

    /// <summary>Gets the failed health checks of a service.</summary>
    /// <param name="serviceId">The unique identifier of the service.</param>
    /// <param name="hoursBack">The number of hours to look back for failed checks.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>An <see cref="IActionResult"/> containing the failed health checks.</returns>
    Task<IActionResult> GetFailedChecks(Guid serviceId, int hoursBack = 24, CancellationToken cancellationToken = default);
}
