#nullable enable

namespace DotnetServiceScaffold.Infrastructure.ServiceMesh;

/// <summary>
/// Defines configuration options for integrating with a service mesh sidecar proxy,
/// including administrative API endpoint settings, readiness probe timeouts, and mesh identification.
/// </summary>
public interface IServiceMeshOptions
{
    /// <summary>
    /// Base HTTP or HTTPS URL of the sidecar proxy administration API (e.g., "http://localhost:15000").
    /// Must be a valid absolute URL without a trailing slash. Cannot be null or empty.
    /// </summary>
    string AdminEndpoint { get; set; }

    /// <summary>
    /// Duration in seconds to wait when probing sidecar proxy readiness during startup.
    /// Must be between 1 and 60 seconds (defaults to 5 seconds) to prevent blocking application startup.
    /// </summary>
    int ReadinessTimeoutSeconds { get; set; }

    /// <summary>
    /// Logical name of the service mesh environment used for diagnostics and telemetry labeling (e.g., "istio", "linkerd", "default").
    /// Must be a non-null, non-empty string of up to 50 characters containing no whitespace other than hyphens.
    /// </summary>
    string MeshName { get; set; }

    /// <summary>
    /// Indicates whether service mesh sidecar proxy integration is active.
    /// When <c>false</c>, sidecar API calls, readiness probes, and header propagation are bypassed. Defaults to <c>true</c>.
    /// </summary>
    bool Enabled { get; set; }
}