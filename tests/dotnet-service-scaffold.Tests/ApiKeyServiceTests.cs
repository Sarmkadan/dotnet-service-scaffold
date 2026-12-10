#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using DotnetServiceScaffold.Application.Services;
using DotnetServiceScaffold.Domain.Enums;
using DotnetServiceScaffold.Domain.Models;
using DotnetServiceScaffold.Infrastructure.Data.Repository;
using DotnetServiceScaffold.Shared.Configuration;
using DotnetServiceScaffold.Shared.Utilities;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace DotnetServiceScaffold.Tests;

public class ApiKeyServiceTests
{
    [Fact]
    public async Task ValidateAsync_ShouldForwardCancellationToken_WhenRequestAborted()
    {
        // Arrange
        var options = new DotnetServiceScaffoldOptions { ApiKeyPrefix = "sk_test_", ApiKeyLength = 32 };
        var presentedKey = ApiKeyCredentials.Generate(options.ApiKeyPrefix, options.ApiKeyLength).PlaintextKey;

        var apiKeyRepository = Substitute.For<IApiKeyRepository>();
        apiKeyRepository.GetByKeyPrefixAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns((ApiKey?)null);
        var userRepository = Substitute.For<IUserRepository>();

        var sut = new ApiKeyService(
            apiKeyRepository,
            userRepository,
            Options.Create(options),
            NullLogger<ApiKeyService>.Instance);

        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        // Act
        var result = await sut.ValidateAsync(presentedKey, "127.0.0.1", cts.Token);

        // Assert
        result.Status.Should().Be(ApiKeyValidationStatus.UnknownKey);
        await apiKeyRepository.Received(1).GetByKeyPrefixAsync(Arg.Any<string>(), cts.Token);
    }
}
