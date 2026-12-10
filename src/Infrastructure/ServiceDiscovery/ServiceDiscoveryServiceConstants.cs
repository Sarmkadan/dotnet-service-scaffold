#nullable enable

namespace DotnetServiceScaffold.Infrastructure.ServiceDiscovery;

/// <summary>
/// Constants for ServiceDiscoveryService.
/// </summary>
internal static class ServiceDiscoveryServiceConstants
{
    /// <summary>
    /// Prefix for cache keys used in service discovery.
    /// </summary>
    public const string CacheKeyPrefix = "discovery:";

    /// <summary>
    /// Log message for cache hits, including the service name and count of instances.
    /// </summary>
    public const string CacheHitLogMessage = "Cache hit for {ServiceName} ({Count} instance(s))";

    /// <summary>
    /// Default service name used when none is specified.
    /// </summary>
    public const string DefaultServiceName = "dotnet-service";

    /// <summary>
    /// Message indicating no healthy instances were found for a service.
    /// </summary>
    public const string NoHealthyInstancesMessage = "No healthy instances found for service '{serviceName}'.";

    /// <summary>
    /// Error code for when no healthy instances are found.
    /// </summary>
    public const string NoHealthyInstancesErrorCode = "NO_HEALTHY_INSTANCES";

    /// <summary>
    /// Log message for self-registration of a service instance.
    /// </summary>
    public const string SelfRegisteredLogMessage = "Self-registered as {ServiceName} ({InstanceId}) via {Provider}";

    /// <summary>
    /// Log message for failed self-registration of a service instance.
    /// </summary>
    public const string SelfRegistrationFailedLogMessage = "Self-registration failed via {Provider}: {Error}";

    /// <summary>
    /// Log message for self-deregistration of a service instance.
    /// </summary>
    public const string SelfDeregisteredLogMessage = "Self-deregistered instance {InstanceId} via {Provider}";

    /// <summary>
    /// Message indicating that service catalog enumeration requires a registry-based provider.
    /// </summary>
    public const string ServiceCatalogEnumRequiresRegistryMessage = "Service catalog enumeration requires a registry-based provider.";

    /// <summary>
    /// Error code for when a provider is unsupported.
    /// </summary>
    public const string ProviderUnsupportedErrorCode = "PROVIDER_UNSUPPORTED";

    /// <summary>
    /// Log message for cache invalidation for a specific service.
    /// </summary>
    public const string CacheInvalidatedForServiceLogMessage = "Cache invalidated for service {ServiceName}";

    /// <summary>
    /// Log message for full cache invalidation.
    /// </summary>
    public const string DiscoveryCacheFullyInvalidatedLogMessage = "Discovery cache fully invalidated";

    /// <summary>
    /// Log message indicating that self-registration is disabled.
    /// </summary>
    public const string SelfRegistrationDisabledLogMessage = "Self-registration is disabled, skipping heartbeat update";

    /// <summary>
    /// Log message for successful heartbeat updates.
    /// </summary>
    public const string HeartbeatUpdatedLogMessage = "Heartbeat updated for instance {InstanceId} via {Provider}";

    /// <summary>
    /// Log message for failed heartbeat updates.
    /// </summary>
    public const string FailedToUpdateHeartbeatLogMessage = "Failed to update heartbeat for instance {InstanceId} via {Provider}: {Error}";
}
