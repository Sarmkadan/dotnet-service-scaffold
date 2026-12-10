#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

namespace DotnetServiceScaffold.Tests.Infrastructure.Integration;

/// <summary>
/// Interface for unit tests of <see cref="DotnetServiceScaffold.Infrastructure.Integration.WebhookClient"/> SSRF protection.
/// </summary>
public interface IWebhookClientTests
{
    Task DeliverAsync_BlockedIpLiteralUrl_ThrowsArgumentException(string webhookUrl);
    void IsBlockedAddress_BlockedAddress_ReturnsTrue(string address);
    void IsBlockedAddress_PublicAddress_ReturnsFalse(string address);
    Task ResolveAndVetAsync_HostResolvingToBlockedAddress_ThrowsHttpRequestException(string host, string[] resolvedAddresses);
    Task ResolveAndVetAsync_HostResolvingToPublicAddresses_ReturnsAddresses();
}
