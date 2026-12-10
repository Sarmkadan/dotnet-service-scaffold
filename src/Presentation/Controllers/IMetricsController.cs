#nullable enable
using Microsoft.AspNetCore.Mvc;

namespace DotnetServiceScaffold.Presentation.Controllers;

/// <summary>
/// Defines the contract for the metrics controller exposing Prometheus metrics endpoints.
/// </summary>
public interface IMetricsController
{
    /// <summary>
    /// Gets all Prometheus metrics in the default text format.
    /// </summary>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <returns>
    /// An <see cref="IActionResult"/> containing the metrics in Prometheus text format (text/plain; version=0.0.4; charset=utf-8).
    /// Returns 200 OK on success.
    /// </returns>
    Task<IActionResult> GetMetrics(CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets Prometheus metrics filtered by category.
    /// </summary>
    /// <param name="category">The metric category to filter by (e.g., "http", "db", "cache"). Case-insensitive.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <returns>
    /// An <see cref="IActionResult"/> containing the filtered metrics in Prometheus text format.
    /// Returns 200 OK on success, 404 Not Found if the category does not exist.
    /// </returns>
    Task<IActionResult> GetMetricsByCategory(string category, CancellationToken cancellationToken = default);

    /// <summary>
    /// Resets all collected metrics to their initial state.
    /// </summary>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <returns>
    /// An <see cref="IActionResult"/> indicating the result of the reset operation.
    /// Returns 200 OK on success.
    /// </returns>
    Task<IActionResult> ResetMetrics(CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets a summary of all metrics including counts and categories.
    /// </summary>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <returns>
    /// An <see cref="IActionResult"/> containing a JSON summary with total metric count, category breakdown, and last collection timestamp.
    /// Returns 200 OK on success.
    /// </returns>
    Task<IActionResult> GetMetricsSummary(CancellationToken cancellationToken = default);
}