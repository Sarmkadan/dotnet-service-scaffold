#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System.Net;
using DotnetServiceScaffold.Infrastructure.Data;
using DotnetServiceScaffold.Infrastructure.Integration;
using DotnetServiceScaffold.Infrastructure.Metrics;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NSubstitute;

namespace DotnetServiceScaffold.Tests.Infrastructure.Integration;

/// <summary>
/// Unit tests for <see cref="WebhookClient"/> SSRF protection: URL validation of IP literals
/// and connect-time vetting of resolved addresses.
/// </summary>
public class WebhookClientTests : IDisposable, IWebhookClientTests
{
    private readonly HttpClient _httpClient;
    private readonly ServiceScaffoldDbContext _dbContext;
    private readonly WebhookClient _client;
    private bool _disposed;

    public WebhookClientTests()
    {
        _httpClient = new HttpClient();
        _dbContext = new ServiceScaffoldDbContext(
            new DbContextOptionsBuilder<ServiceScaffoldDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options,
            Substitute.For<ILogger<ServiceScaffoldDbContext>>());
        _client = new WebhookClient(
            _httpClient,
            Substitute.For<ILogger<WebhookClient>>(),
            _dbContext,
            Substitute.For<IMetricsService>());
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _httpClient.Dispose();
        _dbContext.Dispose();
        _disposed = true;
    }

    [Theory]
    [InlineData("http://[::1]/hook")]
    [InlineData("http://[0:0:0:0:0:0:0:1]/hook")]
    [InlineData("http://[::]/hook")]
    [InlineData("http://[fe80::1]/hook")]
    [InlineData("http://[fd00::1]/hook")]
    [InlineData("http://[fc00::1]/hook")]
    [InlineData("http://[::ffff:127.0.0.1]/hook")]
    [InlineData("http://[::ffff:169.254.169.254]/hook")]
    [InlineData("http://[::ffff:10.0.0.5]/hook")]
    [InlineData("http://127.0.0.2/hook")]
    [InlineData("http://10.1.2.3/hook")]
    [InlineData("http://172.16.0.1/hook")]
    [InlineData("http://192.168.1.1/hook")]
    [InlineData("http://169.254.169.254/latest/meta-data")]
    [InlineData("http://100.64.0.1/hook")]
    [InlineData("http://0.0.0.0/hook")]
    public async Task DeliverAsync_BlockedIpLiteralUrl_ThrowsArgumentException(string webhookUrl)
    {
        // Arrange
        var payload = new { Event = "test" };

        // Act
        Func<Task> act = () => _client.DeliverAsync(webhookUrl, payload);

        // Assert
        await act.Should().ThrowAsync<ArgumentException>();
    }

    [Theory]
    [InlineData("0.0.0.0")]
    [InlineData("127.255.255.255")]
    [InlineData("10.255.255.255")]
    [InlineData("100.127.255.255")]
    [InlineData("169.254.0.1")]
    [InlineData("172.31.255.255")]
    [InlineData("192.168.0.1")]
    [InlineData("::")]
    [InlineData("::1")]
    [InlineData("fe80::1")]
    [InlineData("febf::1")]
    [InlineData("fd12:3456::1")]
    [InlineData("::ffff:127.0.0.1")]
    [InlineData("::ffff:169.254.169.254")]
    public void IsBlockedAddress_BlockedAddress_ReturnsTrue(string address)
    {
        // Arrange
        var ip = IPAddress.Parse(address);

        // Act
        var result = WebhookClient.IsBlockedAddress(ip);

        // Assert
        result.Should().BeTrue();
    }

    [Theory]
    [InlineData("93.184.216.34")]
    [InlineData("172.15.255.255")]
    [InlineData("172.32.0.1")]
    [InlineData("100.63.255.255")]
    [InlineData("100.128.0.1")]
    [InlineData("169.253.0.1")]
    [InlineData("2606:2800:220:1:248:1893:25c8:1946")]
    [InlineData("::ffff:93.184.216.34")]
    public void IsBlockedAddress_PublicAddress_ReturnsFalse(string address)
    {
        // Arrange
        var ip = IPAddress.Parse(address);

        // Act
        var result = WebhookClient.IsBlockedAddress(ip);

        // Assert
        result.Should().BeFalse();
    }

    [Theory]
    [InlineData("127.0.0.1.nip.io", new[] { "127.0.0.1" })]
    [InlineData("rebind.example", new[] { "169.254.169.254" })]
    [InlineData("mixed.example", new[] { "93.184.216.34", "10.0.0.5" })]
    [InlineData("ipv6-loopback.example", new[] { "::1" })]
    [InlineData("mapped-metadata.example", new[] { "::ffff:169.254.169.254" })]
    public async Task ResolveAndVetAsync_HostResolvingToBlockedAddress_ThrowsHttpRequestException(string host, string[] resolvedAddresses)
    {
        // Arrange
        var addresses = resolvedAddresses.Select(IPAddress.Parse).ToArray();
        Task<IPAddress[]> Resolver(string _, CancellationToken __) => Task.FromResult(addresses);

        // Act
        Func<Task> act = () => WebhookClient.ResolveAndVetAsync(host, Resolver, CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<HttpRequestException>();
    }

    [Fact]
    public async Task ResolveAndVetAsync_HostResolvingToPublicAddresses_ReturnsAddresses()
    {
        // Arrange
        var expected = new[] { IPAddress.Parse("93.184.216.34"), IPAddress.Parse("2606:2800:220:1:248:1893:25c8:1946") };
        Task<IPAddress[]> Resolver(string _, CancellationToken __) => Task.FromResult(expected);

        // Act
        var result = await WebhookClient.ResolveAndVetAsync("example.com", Resolver, CancellationToken.None);

        // Assert
        result.Should().BeEquivalentTo(expected);
    }
}
