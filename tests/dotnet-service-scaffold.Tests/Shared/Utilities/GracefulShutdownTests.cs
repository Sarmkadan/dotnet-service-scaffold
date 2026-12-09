#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using DotnetServiceScaffold.Shared.Utilities;
using FluentAssertions;
using Xunit;

namespace DotnetServiceScaffold.Tests.Shared.Utilities;

/// <summary>
/// Tests for the GracefulShutdown class.
/// </summary>
public class GracefulShutdownTests
{
    private static readonly Func<CancellationToken, Task> NoOpHandler = _ => Task.CompletedTask;

    /// <summary>
    /// Tests that a valid handler is registered and counted.
    /// </summary>
    [Fact]
    public void Register_ShouldAddHandler_WhenArgumentsAreValid()
    {
        // Arrange
        var shutdown = new GracefulShutdown();

        // Act
        shutdown.Register("db", NoOpHandler);

        // Assert
        shutdown.HandlerCount.Should().Be(1);
    }

    /// <summary>
    /// Tests that a null or blank handler name is rejected.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Register_ShouldThrowArgumentException_WhenNameIsNullOrWhitespace(string? name)
    {
        // Arrange
        var shutdown = new GracefulShutdown();

        // Act
        var act = () => shutdown.Register(name!, NoOpHandler);

        // Assert
        act.Should().Throw<ArgumentException>();
        shutdown.HandlerCount.Should().Be(0);
    }

    /// <summary>
    /// Tests that a null handler is rejected.
    /// </summary>
    [Fact]
    public void Register_ShouldThrowArgumentNullException_WhenHandlerIsNull()
    {
        // Arrange
        var shutdown = new GracefulShutdown();

        // Act
        var act = () => shutdown.Register("db", null!);

        // Assert
        act.Should().Throw<ArgumentNullException>().WithParameterName("handler");
        shutdown.HandlerCount.Should().Be(0);
    }

    /// <summary>
    /// Tests that registering a second handler under an existing name is rejected.
    /// </summary>
    [Fact]
    public void Register_ShouldThrowInvalidOperationException_WhenNameIsAlreadyRegistered()
    {
        // Arrange
        var shutdown = new GracefulShutdown();
        shutdown.Register("db", NoOpHandler);

        // Act
        var act = () => shutdown.Register("db", _ => Task.CompletedTask);

        // Assert
        act.Should().Throw<InvalidOperationException>().WithMessage("*'db'*");
        shutdown.HandlerCount.Should().Be(1);
    }

    /// <summary>
    /// Tests that the same handler instance cannot be registered twice under different names.
    /// </summary>
    [Fact]
    public void Register_ShouldThrowInvalidOperationException_WhenSameHandlerInstanceIsRegisteredAgain()
    {
        // Arrange
        var shutdown = new GracefulShutdown();
        shutdown.Register("first", NoOpHandler);

        // Act
        var act = () => shutdown.Register("second", NoOpHandler);

        // Assert
        act.Should().Throw<InvalidOperationException>().WithMessage("*'second'*");
        shutdown.HandlerCount.Should().Be(1);
    }

    /// <summary>
    /// Tests that handlers cannot be registered once shutdown has begun.
    /// </summary>
    [Fact]
    public async Task Register_ShouldThrowInvalidOperationException_WhenShutdownHasBegun()
    {
        // Arrange
        var shutdown = new GracefulShutdown();
        await shutdown.ShutdownAsync(TimeSpan.FromSeconds(5));

        // Act
        var act = () => shutdown.Register("late", NoOpHandler);

        // Assert
        act.Should().Throw<InvalidOperationException>()
            .WithMessage(GracefulShutdownConstants.RegisterAfterShutdownMessage);
        shutdown.HandlerCount.Should().Be(0);
    }

    /// <summary>
    /// Tests that a non-positive timeout is rejected.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task ShutdownAsync_ShouldThrowArgumentOutOfRangeException_WhenTimeoutIsNotPositive(int seconds)
    {
        // Arrange
        var shutdown = new GracefulShutdown();
        var timeout = TimeSpan.FromSeconds(seconds);

        // Act
        var act = () => shutdown.ShutdownAsync(timeout);

        // Assert
        await act.Should().ThrowAsync<ArgumentOutOfRangeException>().WithParameterName("timeout");
        shutdown.IsShutdownStarted.Should().BeFalse();
    }

    /// <summary>
    /// Tests that a rejected timeout does not start shutdown, so a valid call still succeeds afterwards.
    /// </summary>
    [Fact]
    public async Task ShutdownAsync_ShouldStillAllowShutdown_WhenPreviousTimeoutWasRejected()
    {
        // Arrange
        var shutdown = new GracefulShutdown();
        var invoked = false;
        shutdown.Register("db", _ =>
        {
            invoked = true;
            return Task.CompletedTask;
        });

        // Act
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => shutdown.ShutdownAsync(TimeSpan.Zero));
        await shutdown.ShutdownAsync(TimeSpan.FromSeconds(5));

        // Assert
        invoked.Should().BeTrue();
        shutdown.IsShutdownStarted.Should().BeTrue();
    }

    /// <summary>
    /// Tests that every registered handler runs during shutdown and receives a live token.
    /// </summary>
    [Fact]
    public async Task ShutdownAsync_ShouldRunAllHandlers_WhenCalled()
    {
        // Arrange
        var shutdown = new GracefulShutdown();
        var calls = new List<string>();
        var tokensCancelled = new List<bool>();
        shutdown.Register("cache", ct =>
        {
            lock (calls)
            {
                calls.Add("cache");
                tokensCancelled.Add(ct.IsCancellationRequested);
            }
            return Task.CompletedTask;
        });
        shutdown.Register("queue", async ct =>
        {
            await Task.Delay(10, ct);
            lock (calls)
            {
                calls.Add("queue");
                tokensCancelled.Add(ct.IsCancellationRequested);
            }
        });

        // Act
        await shutdown.ShutdownAsync(TimeSpan.FromSeconds(5));

        // Assert
        calls.Should().BeEquivalentTo(["cache", "queue"]);
        tokensCancelled.Should().AllBeEquivalentTo(false);
        shutdown.IsShutdownStarted.Should().BeTrue();
    }

    /// <summary>
    /// Tests that a second shutdown request is rejected and does not run handlers again.
    /// </summary>
    [Fact]
    public async Task ShutdownAsync_ShouldThrowInvalidOperationException_WhenCalledTwice()
    {
        // Arrange
        var shutdown = new GracefulShutdown();
        var runs = 0;
        shutdown.Register("db", _ =>
        {
            Interlocked.Increment(ref runs);
            return Task.CompletedTask;
        });
        await shutdown.ShutdownAsync(TimeSpan.FromSeconds(5));

        // Act
        var act = () => shutdown.ShutdownAsync(TimeSpan.FromSeconds(5));

        // Assert
        (await act.Should().ThrowAsync<InvalidOperationException>())
            .WithMessage(GracefulShutdownConstants.ShutdownAlreadyStartedMessage);
        runs.Should().Be(1);
    }

    /// <summary>
    /// Tests that shutdown throws TimeoutException when a handler does not finish in time.
    /// </summary>
    [Fact]
    public async Task ShutdownAsync_ShouldThrowTimeoutException_WhenHandlerExceedsTimeout()
    {
        // Arrange
        var shutdown = new GracefulShutdown();
        shutdown.Register("stuck", _ => Task.Delay(Timeout.Infinite));

        // Act
        var act = () => shutdown.ShutdownAsync(TimeSpan.FromMilliseconds(50));

        // Assert
        await act.Should().ThrowAsync<TimeoutException>();
        shutdown.IsShutdownStarted.Should().BeTrue();
    }

    /// <summary>
    /// Tests that the handler token is cancelled when the timeout elapses.
    /// </summary>
    [Fact]
    public async Task ShutdownAsync_ShouldCancelHandlerToken_WhenTimeoutElapses()
    {
        // Arrange
        var shutdown = new GracefulShutdown();
        var tokenCancelled = new TaskCompletionSource();
        shutdown.Register("slow", async ct =>
        {
            try
            {
                await Task.Delay(Timeout.Infinite, ct);
            }
            catch (OperationCanceledException)
            {
                tokenCancelled.TrySetResult();
            }
        });

        // Act
        // Whether the call reports a timeout depends on which side of the deadline the handler's
        // cancellation-driven return lands, so only the cancellation itself is asserted here.
        try
        {
            await shutdown.ShutdownAsync(TimeSpan.FromMilliseconds(50));
        }
        catch (TimeoutException)
        {
        }

        // Assert
        await tokenCancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    /// <summary>
    /// Tests that a handler fault propagates from shutdown.
    /// </summary>
    [Fact]
    public async Task ShutdownAsync_ShouldPropagateHandlerException_WhenHandlerFails()
    {
        // Arrange
        var shutdown = new GracefulShutdown();
        shutdown.Register("broken", _ => throw new InvalidOperationException("boom"));

        // Act
        var act = () => shutdown.ShutdownAsync(TimeSpan.FromSeconds(5));

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("boom");
    }

    /// <summary>
    /// Tests that shutdown with no handlers completes and marks shutdown as started.
    /// </summary>
    [Fact]
    public async Task ShutdownAsync_ShouldComplete_WhenNoHandlersAreRegistered()
    {
        // Arrange
        var shutdown = new GracefulShutdown();

        // Act
        await shutdown.ShutdownAsync(TimeSpan.FromSeconds(1));

        // Assert
        shutdown.IsShutdownStarted.Should().BeTrue();
    }
}
