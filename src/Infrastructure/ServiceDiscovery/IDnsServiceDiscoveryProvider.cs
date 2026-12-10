using DotnetServiceScaffold.Domain.Models;
using DotnetServiceScaffold.Shared.Models;

namespace DotnetServiceScaffold.Infrastructure.ServiceDiscovery;

/// <summary>
/// Provides DNS-based service discovery operations for registering, resolving, and monitoring service instances.
/// </summary>
public interface IDnsServiceDiscoveryProvider
{
    /// <summary>
    /// Resolves all healthy instances of a service by querying DNS SRV and A/AAAA records.
    /// </summary>
    /// <param name="serviceName">The logical service name (e.g., "api-gateway"). Must not be null or empty.</param>
    /// <param name="cancellationToken">Token to cancel the DNS query.</param>
    /// <returns>
    /// A <see cref="Result{T}"/> containing the list of discovered <see cref="ServiceDiscoveryRecord"/> instances on success,
    /// or a failure with code "NotFound" if the service has no registered instances,
    /// or "DnsError" if the DNS query fails.
    /// </returns>
    Task<Result<IReadOnlyList<ServiceDiscoveryRecord>>> ResolveAsync(
        string serviceName,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Registers a service instance by creating/updating DNS records (SRV, A/AAAA, TXT) for the instance.
    /// </summary>
    /// <param name="record">The service instance metadata to register. <see cref="ServiceDiscoveryRecord.InstanceId"/> must be set.</param>
    /// <param name="cancellationToken">Token to cancel the registration operation.</param>
    /// <returns>
    /// A <see cref="Result"/> indicating success, or failure with code "InvalidArgument" if <paramref name="record"/> is invalid,
    /// or "DnsError" if the DNS update fails.
    /// </returns>
    Task<Result> RegisterAsync(
        ServiceDiscoveryRecord record,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deregisters a service instance by removing its DNS records.
    /// </summary>
    /// <param name="instanceId">The unique identifier of the instance to deregister. Must not be <see cref="Guid.Empty"/>.</param>
    /// <param name="cancellationToken">Token to cancel the deregistration operation.</param>
    /// <returns>
    /// A <see cref="Result"/> indicating success, or failure with code "NotFound" if the instance was not registered,
    /// or "DnsError" if the DNS update fails.
    /// </returns>
    Task<Result> DeregisterAsync(
        Guid instanceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Subscribes to real-time changes in the set of healthy instances for a service.
    /// </summary>
    /// <param name="serviceName">The logical service name to watch. Must not be null or empty.</param>
    /// <param name="cancellationToken">Token to cancel the subscription. When cancelled, the enumeration completes.</param>
    /// <returns>
    /// An <see cref="IAsyncEnumerable{T}"/> that yields the current full set of instances on each change.
    /// The first yield occurs immediately with the current snapshot.
    /// Enumeration ends when <paramref name="cancellationToken"/> is triggered or the provider shuts down.
    /// </returns>
    IAsyncEnumerable<IReadOnlyList<ServiceDiscoveryRecord>> WatchAsync(
        string serviceName,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks whether the underlying DNS infrastructure is reachable and operational.
    /// </summary>
    /// <param name="cancellationToken">Token to cancel the health check.</param>
    /// <returns>
    /// <c>true</c> if the DNS server responds successfully; <c>false</c> on timeout, network error, or DNS server failure.
    /// This method does not throw; all exceptions are caught and mapped to <c>false</c>.
    /// </returns>
    Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default);
}
