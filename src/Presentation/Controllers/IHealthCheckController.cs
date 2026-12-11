#nullable enable

using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;

namespace DotnetServiceScaffold.Presentation.Controllers;

/// <summary>
/// Contract for the health check endpoints. Each method returns a JSON envelope with a <c>success</c> flag and a <c>data</c> payload.
/// An unknown service yields <c>404 Not Found</c> from the history, status and failure endpoints.
/// </summary>
public interface IHealthCheckController
{
    /// <summary>
    /// Runs an immediate HTTP health check against the service's configured health check URL.
    /// The result is persisted and the service's record is updated.
    /// </summary>
    /// <param name="serviceId">The unique identifier of the service to check.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests. Cancelling aborts the check and propagates <see cref="OperationCanceledException"/>.</param>
    /// <returns>
    /// An <see cref="IActionResult"/>: <c>200 OK</c> with the stored result (status, HTTP status code, response time in milliseconds, timestamp, error message),
    /// <c>404 Not Found</c> if the service does not exist, or <c>500 Internal Server Error</c> for other domain failures, such as a disabled service.
    /// </returns>
    Task<IActionResult> CheckServiceHealth(Guid serviceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the most recent health check results for a service, newest first.
    /// </summary>
    /// <param name="serviceId">The unique identifier of the service.</param>
    /// <param name="count">The maximum number of results to return. Defaults to 20. No range check is applied; the value is passed through to the repository as-is.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>
    /// An <see cref="IActionResult"/>: <c>200 OK</c> with <c>count</c> and the result list, or <c>404 Not Found</c> if the service does not exist.
    /// </returns>
    Task<IActionResult> GetHealthHistory(Guid serviceId, int count = 20, CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the current health status and the success rate over the last 60 minutes.
    /// Reads only; no health check is performed.
    /// </summary>
    /// <param name="serviceId">The unique identifier of the service.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>
    /// An <see cref="IActionResult"/>: <c>200 OK</c> with the status, the success rate formatted as a percentage string (for example <c>"98.50%"</c>) and a UTC timestamp,
    /// or <c>404 Not Found</c> if the service does not exist.
    /// </returns>
    Task<IActionResult> GetHealthStatus(Guid serviceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the failed health check results for a service within a time window ending now.
    /// </summary>
    /// <param name="serviceId">The unique identifier of the service.</param>
    /// <param name="hoursBack">The look-back window in hours. Defaults to 24. No range check is applied.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>
    /// An <see cref="IActionResult"/>: <c>200 OK</c> with <c>count</c> and the failed results (an empty list if none),
    /// or <c>404 Not Found</c> if the service does not exist.
    /// </returns>
    Task<IActionResult> GetFailedChecks(Guid serviceId, int hoursBack = 24, CancellationToken cancellationToken = default);
}
