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
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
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

    [Fact]
    public async Task CreateAsync_ShouldReturnKeyThatValidates_AndStoreOnlyDigest()
    {
        // Arrange
        var settings = CreateSettings();
        var userId = Guid.NewGuid();
        var store = new List<ApiKey>();
        var apiKeyRepository = CreateApiKeyRepository(store);
        var userRepository = CreateUserRepository(CreateUser(userId));
        var sut = CreateSut(apiKeyRepository.Object, userRepository.Object, settings);

        // Act
        var issued = await sut.CreateAsync(userId, "ci", [ApiKeyScopes.Read]);
        var validation = await sut.ValidateAsync(issued.PlaintextKey, "203.0.113.5");

        // Assert
        ApiKeyCredentials.TryParse(issued.PlaintextKey, settings.ApiKeyPrefix, out var keyId, out var secret).Should().BeTrue();
        var stored = store.Should().ContainSingle().Subject;
        stored.KeyHash.Should().NotBe(issued.PlaintextKey);
        stored.KeyHash.Should().NotContain(secret);
        stored.KeyHash.Should().Be(ApiKeyCredentials.ComputeSecretHash(secret));
        stored.KeyPrefix.Should().Be(keyId);
        validation.Status.Should().Be(ApiKeyValidationStatus.Valid);
        validation.ApiKey.Should().BeSameAs(stored);
    }

    [Fact]
    public async Task CreateAsync_ShouldNormalizeScopes_WhenTrimmedLowerCasedAndDuplicated()
    {
        // Arrange
        var userId = Guid.NewGuid();
        var store = new List<ApiKey>();
        var sut = CreateSut(CreateApiKeyRepository(store).Object, CreateUserRepository(CreateUser(userId)).Object);

        // Act
        var issued = await sut.CreateAsync(userId, "ci", [" Read ", "ADMIN", "read", "   ", "  register"]);

        // Assert
        issued.ApiKey.AllowedScopes.Should().Be("read,admin,register");
        store.Should().ContainSingle().Which.AllowedScopes.Should().Be("read,admin,register");
    }

    [Fact]
    public async Task CreateAsync_ShouldThrowArgumentException_WhenScopeIsUnknown()
    {
        // Arrange
        var userId = Guid.NewGuid();
        var store = new List<ApiKey>();
        var apiKeyRepository = CreateApiKeyRepository(store);
        var sut = CreateSut(apiKeyRepository.Object, CreateUserRepository(CreateUser(userId)).Object);

        // Act
        Func<Task> act = () => sut.CreateAsync(userId, "ci", ["read", "superuser"]);

        // Assert
        await act.Should().ThrowAsync<ArgumentException>().WithParameterName("scopes");
        store.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateAsync_ShouldThrowArgumentException_WhenScopeListIsEmpty()
    {
        // Arrange
        var userId = Guid.NewGuid();
        var store = new List<ApiKey>();
        var sut = CreateSut(CreateApiKeyRepository(store).Object, CreateUserRepository(CreateUser(userId)).Object);

        // Act
        Func<Task> act = () => sut.CreateAsync(userId, "ci", []);

        // Assert
        await act.Should().ThrowAsync<ArgumentException>().WithParameterName("scopes");
        store.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateAsync_ShouldThrowKeyNotFoundException_WhenUserDoesNotExist()
    {
        // Arrange
        var store = new List<ApiKey>();
        var sut = CreateSut(CreateApiKeyRepository(store).Object, CreateUserRepository().Object);

        // Act
        Func<Task> act = () => sut.CreateAsync(Guid.NewGuid(), "ci", [ApiKeyScopes.Read]);

        // Assert
        await act.Should().ThrowAsync<KeyNotFoundException>();
        store.Should().BeEmpty();
    }

    [Theory]
    [InlineData("not-a-key")]
    [InlineData("sk_other_ABCDEFGHIJKL.secret")]
    [InlineData("sk_test_ABC.secret")]
    public async Task ValidateAsync_ShouldReturnMalformed_WhenKeyCannotBeParsed(string presentedKey)
    {
        // Arrange
        var apiKeyRepository = CreateApiKeyRepository(new List<ApiKey>());
        var sut = CreateSut(apiKeyRepository.Object, CreateUserRepository().Object);

        // Act
        var result = await sut.ValidateAsync(presentedKey, "203.0.113.5");

        // Assert
        result.Status.Should().Be(ApiKeyValidationStatus.Malformed);
        apiKeyRepository.Verify(r => r.GetByKeyPrefixAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ValidateAsync_ShouldReturnUnknownKey_WhenKeyIdIsNotStored()
    {
        // Arrange
        var settings = CreateSettings();
        var presentedKey = ApiKeyCredentials.Generate(settings.ApiKeyPrefix, settings.ApiKeyLength).PlaintextKey;
        var sut = CreateSut(CreateApiKeyRepository(new List<ApiKey>()).Object, CreateUserRepository().Object, settings);

        // Act
        var result = await sut.ValidateAsync(presentedKey, "203.0.113.5");

        // Assert
        result.Status.Should().Be(ApiKeyValidationStatus.UnknownKey);
        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public async Task ValidateAsync_ShouldReturnSecretMismatch_WhenSecretIsWrong()
    {
        // Arrange
        var settings = CreateSettings();
        var userId = Guid.NewGuid();
        var generated = GenerateKey(settings);
        var stored = NewStoredKey(userId, generated);
        var sut = CreateSut(CreateApiKeyRepository([stored]).Object, CreateUserRepository(CreateUser(userId)).Object, settings);
        var presentedKey = $"{settings.ApiKeyPrefix}{generated.KeyId}.not-the-real-secret";

        // Act
        var result = await sut.ValidateAsync(presentedKey, "203.0.113.5");

        // Assert
        result.Status.Should().Be(ApiKeyValidationStatus.SecretMismatch);
    }

    [Fact]
    public async Task ValidateAsync_ShouldReturnInactive_WhenKeyIsRevoked()
    {
        // Arrange
        var settings = CreateSettings();
        var userId = Guid.NewGuid();
        var generated = GenerateKey(settings);
        var stored = NewStoredKey(userId, generated);
        stored.IsActive = false;
        var sut = CreateSut(CreateApiKeyRepository([stored]).Object, CreateUserRepository(CreateUser(userId)).Object, settings);

        // Act
        var result = await sut.ValidateAsync(generated.PlaintextKey, "203.0.113.5");

        // Assert
        result.Status.Should().Be(ApiKeyValidationStatus.Inactive);
    }

    [Fact]
    public async Task ValidateAsync_ShouldReturnExpired_WhenKeyIsPastExpiry()
    {
        // Arrange
        var settings = CreateSettings();
        var userId = Guid.NewGuid();
        var generated = GenerateKey(settings);
        var stored = NewStoredKey(userId, generated);
        stored.ExpiresAt = DateTime.UtcNow.AddMinutes(-1);
        var sut = CreateSut(CreateApiKeyRepository([stored]).Object, CreateUserRepository(CreateUser(userId)).Object, settings);

        // Act
        var result = await sut.ValidateAsync(generated.PlaintextKey, "203.0.113.5");

        // Assert
        result.Status.Should().Be(ApiKeyValidationStatus.Expired);
    }

    [Fact]
    public async Task ValidateAsync_ShouldReturnIpNotAllowed_WhenSourceIsNotOnAllowList()
    {
        // Arrange
        var settings = CreateSettings();
        var userId = Guid.NewGuid();
        var generated = GenerateKey(settings);
        var stored = NewStoredKey(userId, generated);
        stored.AllowedIps = "10.0.0.1";
        var sut = CreateSut(CreateApiKeyRepository([stored]).Object, CreateUserRepository(CreateUser(userId)).Object, settings);

        // Act
        var result = await sut.ValidateAsync(generated.PlaintextKey, "10.0.0.9");

        // Assert
        result.Status.Should().Be(ApiKeyValidationStatus.IpNotAllowed);
    }

    [Fact]
    public async Task ValidateAsync_ShouldReturnUserNotFound_WhenOwningUserIsDeleted()
    {
        // Arrange
        var settings = CreateSettings();
        var generated = GenerateKey(settings);
        var stored = NewStoredKey(Guid.NewGuid(), generated);
        var apiKeyRepository = CreateApiKeyRepository([stored]);
        var sut = CreateSut(apiKeyRepository.Object, CreateUserRepository().Object, settings);

        // Act
        var result = await sut.ValidateAsync(generated.PlaintextKey, "203.0.113.5");

        // Assert
        result.Status.Should().Be(ApiKeyValidationStatus.UserNotFound);
        apiKeyRepository.Verify(r => r.UpdateAsync(It.IsAny<ApiKey>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ValidateAsync_ShouldIncrementUsageAndSetLastUsed_WhenValid()
    {
        // Arrange
        var settings = CreateSettings();
        var userId = Guid.NewGuid();
        var generated = GenerateKey(settings);
        var stored = NewStoredKey(userId, generated);
        stored.ApiCallsCount = 4;
        var apiKeyRepository = CreateApiKeyRepository([stored]);
        var sut = CreateSut(apiKeyRepository.Object, CreateUserRepository(CreateUser(userId)).Object, settings);

        // Act
        var result = await sut.ValidateAsync(generated.PlaintextKey, "203.0.113.5");

        // Assert
        result.Status.Should().Be(ApiKeyValidationStatus.Valid);
        stored.ApiCallsCount.Should().Be(5);
        stored.LastUsedAt.Should().NotBeNull().And.BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
        apiKeyRepository.Verify(r => r.UpdateAsync(stored, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RevokeAsync_ShouldThrowKeyNotFoundException_WhenKeyBelongsToAnotherUser()
    {
        // Arrange
        var settings = CreateSettings();
        var ownerId = Guid.NewGuid();
        var stored = NewStoredKey(ownerId, GenerateKey(settings));
        var apiKeyRepository = CreateApiKeyRepository([stored]);
        var sut = CreateSut(apiKeyRepository.Object, CreateUserRepository().Object, settings);

        // Act
        Func<Task> act = () => sut.RevokeAsync(Guid.NewGuid(), stored.Id);

        // Assert
        await act.Should().ThrowAsync<KeyNotFoundException>();
        stored.IsActive.Should().BeTrue();
        apiKeyRepository.Verify(r => r.UpdateAsync(It.IsAny<ApiKey>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RevokeAsync_ShouldBeNoOp_WhenKeyAlreadyRevoked()
    {
        // Arrange
        var settings = CreateSettings();
        var userId = Guid.NewGuid();
        var stored = NewStoredKey(userId, GenerateKey(settings));
        var apiKeyRepository = CreateApiKeyRepository([stored]);
        var sut = CreateSut(apiKeyRepository.Object, CreateUserRepository().Object, settings);

        // Act
        await sut.RevokeAsync(userId, stored.Id);
        Func<Task> secondRevoke = () => sut.RevokeAsync(userId, stored.Id);

        // Assert
        await secondRevoke.Should().NotThrowAsync();
        stored.IsActive.Should().BeFalse();
        apiKeyRepository.Verify(r => r.UpdateAsync(stored, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RotateAsync_ShouldIssueReplacementWithSameAttributes_AndRevokeOriginal()
    {
        // Arrange
        var settings = CreateSettings();
        var userId = Guid.NewGuid();
        var expiresAt = new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var existing = NewStoredKey(userId, GenerateKey(settings));
        existing.Name = "ci";
        existing.AllowedScopes = "read,register";
        existing.AllowedIps = "10.0.0.1";
        existing.ExpiresAt = expiresAt;
        var store = new List<ApiKey> { existing };
        var apiKeyRepository = CreateApiKeyRepository(store);
        var sut = CreateSut(apiKeyRepository.Object, CreateUserRepository(CreateUser(userId)).Object, settings);

        // Act
        var rotated = await sut.RotateAsync(userId, existing.Id);

        // Assert
        rotated.ApiKey.Id.Should().NotBe(existing.Id);
        rotated.ApiKey.UserId.Should().Be(userId);
        rotated.ApiKey.Name.Should().Be("ci");
        rotated.ApiKey.AllowedScopes.Should().Be(existing.AllowedScopes);
        rotated.ApiKey.AllowedIps.Should().Be(existing.AllowedIps);
        rotated.ApiKey.ExpiresAt.Should().Be(expiresAt);
        rotated.ApiKey.KeyPrefix.Should().NotBe(existing.KeyPrefix);
        existing.IsActive.Should().BeFalse();
        store.Should().HaveCount(2);
        apiKeyRepository.Verify(r => r.UpdateAsync(existing, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RotateAsync_ShouldThrowInvalidOperationException_WhenKeyIsRevoked()
    {
        // Arrange
        var settings = CreateSettings();
        var userId = Guid.NewGuid();
        var existing = NewStoredKey(userId, GenerateKey(settings));
        existing.IsActive = false;
        var store = new List<ApiKey> { existing };
        var sut = CreateSut(CreateApiKeyRepository(store).Object, CreateUserRepository(CreateUser(userId)).Object, settings);

        // Act
        Func<Task> act = () => sut.RotateAsync(userId, existing.Id);

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>();
        store.Should().ContainSingle();
    }

    [Fact]
    public async Task ValidateAsync_ShouldNotLogSecret_WhenSecretMismatches()
    {
        // Arrange
        var settings = CreateSettings();
        var userId = Guid.NewGuid();
        var generated = GenerateKey(settings);
        var stored = NewStoredKey(userId, generated);
        var logger = new CapturingLogger();
        var sut = CreateSut(CreateApiKeyRepository([stored]).Object, CreateUserRepository(CreateUser(userId)).Object, settings, logger);
        var wrongSecret = "not-the-real-secret";
        var presentedKey = $"{settings.ApiKeyPrefix}{generated.KeyId}.{wrongSecret}";
        ApiKeyCredentials.TryParse(generated.PlaintextKey, settings.ApiKeyPrefix, out _, out var realSecret).Should().BeTrue();

        // Act
        await sut.ValidateAsync(presentedKey, "203.0.113.5");

        // Assert
        logger.Messages.Should().NotBeEmpty();
        logger.Messages.Should().OnlyContain(message =>
            !message.Contains(presentedKey, StringComparison.Ordinal)
            && !message.Contains(wrongSecret, StringComparison.Ordinal)
            && !message.Contains(realSecret, StringComparison.Ordinal));
    }

    [Fact]
    public async Task ValidateAsync_ShouldNotLogPresentedValue_WhenKeyIsMalformed()
    {
        // Arrange
        var logger = new CapturingLogger();
        var sut = CreateSut(CreateApiKeyRepository([]).Object, CreateUserRepository().Object, CreateSettings(), logger);
        const string presentedKey = "sk_test_ABC.SECRETTAILVALUE";

        // Act
        await sut.ValidateAsync(presentedKey, "203.0.113.5");

        // Assert
        logger.Messages.Should().NotBeEmpty();
        logger.Messages.Should().OnlyContain(message => !message.Contains("SECRETTAILVALUE", StringComparison.Ordinal));
    }

    private static DotnetServiceScaffoldOptions CreateSettings() =>
        new() { ApiKeyPrefix = "sk_test_", ApiKeyLength = 32 };

    private static GeneratedApiKey GenerateKey(DotnetServiceScaffoldOptions settings) =>
        ApiKeyCredentials.Generate(settings.ApiKeyPrefix, settings.ApiKeyLength);

    private static User CreateUser(Guid id) => new()
    {
        Id = id,
        Email = "owner@example.com",
        FullName = "Key Owner",
        PasswordHash = "hash"
    };

    private static ApiKey NewStoredKey(Guid userId, GeneratedApiKey generated) => new()
    {
        Id = Guid.NewGuid(),
        UserId = userId,
        Name = "test-key",
        KeyHash = generated.SecretHash,
        KeyPrefix = generated.KeyId,
        AllowedScopes = ApiKeyScopes.Read,
        CreatedAt = DateTime.UtcNow
    };

    /// <summary>
    /// Builds an API key repository backed by <paramref name="store"/>. Lookups search the store, and
    /// writes add to or return entities from it.
    /// </summary>
    private static Mock<IApiKeyRepository> CreateApiKeyRepository(IList<ApiKey> store)
    {
        var repository = new Mock<IApiKeyRepository>();
        repository.Setup(r => r.AddAsync(It.IsAny<ApiKey>(), It.IsAny<CancellationToken>()))
            .Returns((ApiKey key, CancellationToken _) =>
            {
                store.Add(key);
                return Task.FromResult(key);
            });
        repository.Setup(r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Returns((Guid id, CancellationToken _) => Task.FromResult(store.FirstOrDefault(k => k.Id == id)));
        repository.Setup(r => r.GetByKeyPrefixAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns((string keyPrefix, CancellationToken _) => Task.FromResult(store.FirstOrDefault(k => k.KeyPrefix == keyPrefix)));
        repository.Setup(r => r.UpdateAsync(It.IsAny<ApiKey>(), It.IsAny<CancellationToken>()))
            .Returns((ApiKey key, CancellationToken _) => Task.FromResult(key));
        return repository;
    }

    private static Mock<IUserRepository> CreateUserRepository(params User[] users)
    {
        var repository = new Mock<IUserRepository>();
        repository.Setup(r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Returns((Guid id, CancellationToken _) => Task.FromResult(users.FirstOrDefault(u => u.Id == id)));
        return repository;
    }

    private static ApiKeyService CreateSut(
        IApiKeyRepository apiKeyRepository,
        IUserRepository userRepository,
        DotnetServiceScaffoldOptions? settings = null,
        ILogger<ApiKeyService>? logger = null) =>
        new(
            apiKeyRepository,
            userRepository,
            Options.Create(settings ?? CreateSettings()),
            logger ?? NullLogger<ApiKeyService>.Instance);

    /// <summary>
    /// Records every formatted log message so that tests can assert on what was written.
    /// </summary>
    private sealed class CapturingLogger : ILogger<ApiKeyService>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Messages.Add(formatter(state, exception));
            if (exception is not null)
                Messages.Add(exception.ToString());
        }
    }
}
