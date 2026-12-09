#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

namespace DotnetServiceScaffold.Shared.Utilities;

/// <summary>
/// Collects named shutdown handlers and runs them concurrently when shutdown is requested.
/// Registration is guarded: duplicate names or handler instances, <see langword="null"/> handlers,
/// non-positive timeouts, and any call made after shutdown has begun are rejected with an exception.
/// Shutdown is one-shot: once <see cref="ShutdownAsync"/> has been called, the instance cannot be reused.
/// </summary>
/// <remarks>
/// Handlers are not ordered. They are all started during <see cref="ShutdownAsync"/> and may complete
/// in any order. Use one <see cref="GracefulShutdown"/> per dependency group if you need sequencing.
/// This type is thread-safe for registration and state queries.
/// </remarks>
public sealed class GracefulShutdown
{
    private readonly object _gate = new();
    private readonly Dictionary<string, Func<CancellationToken, Task>> _handlersByName =
        new(StringComparer.Ordinal);
    private readonly HashSet<Func<CancellationToken, Task>> _registeredHandlers = new();
    private bool _shutdownStarted;

    /// <summary>
    /// Initializes a new instance of the <see cref="GracefulShutdown"/> class with no handlers registered.
    /// </summary>
    public GracefulShutdown()
    {
    }

    /// <summary>
    /// Gets a value indicating whether <see cref="ShutdownAsync"/> has been called.
    /// The value becomes <see langword="true"/> as soon as shutdown begins, before any handler finishes,
    /// and stays <see langword="true"/> even if shutdown later throws <see cref="TimeoutException"/>.
    /// </summary>
    public bool IsShutdownStarted
    {
        get
        {
            lock (_gate)
            {
                return _shutdownStarted;
            }
        }
    }

    /// <summary>
    /// Gets the number of registered shutdown handlers. The count is fixed once shutdown begins,
    /// because registration is rejected after that point.
    /// </summary>
    public int HandlerCount
    {
        get
        {
            lock (_gate)
            {
                return _handlersByName.Count;
            }
        }
    }

    /// <summary>
    /// Registers a named shutdown handler. Handlers must be registered before <see cref="ShutdownAsync"/> is called.
    /// </summary>
    /// <param name="name">A unique, non-empty name for the handler, used in diagnostics. Names are compared ordinally.</param>
    /// <param name="handler">
    /// The delegate invoked during shutdown. It receives a token that is cancelled when the shutdown timeout elapses.
    /// The same delegate instance cannot be registered under two names.
    /// </param>
    /// <exception cref="ArgumentException"><paramref name="name"/> is <see langword="null"/>, empty or whitespace.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="handler"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// A handler with the same name or the same handler instance is already registered, or shutdown has begun.
    /// </exception>
    public void Register(string name, Func<CancellationToken, Task> handler)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(handler);

        lock (_gate)
        {
            if (_shutdownStarted)
            {
                throw new InvalidOperationException(GracefulShutdownConstants.RegisterAfterShutdownMessage);
            }

            if (_handlersByName.ContainsKey(name))
            {
                throw new InvalidOperationException(
                    string.Format(GracefulShutdownConstants.DuplicateNameMessageFormat, name));
            }

            if (!_registeredHandlers.Add(handler))
            {
                throw new InvalidOperationException(
                    string.Format(GracefulShutdownConstants.DuplicateHandlerMessageFormat, name));
            }

            _handlersByName.Add(name, handler);
        }
    }

    /// <summary>
    /// Begins shutdown: starts every registered handler concurrently and waits for all of them to finish.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Validation runs before any state changes. A rejected <paramref name="timeout"/> leaves the instance
    /// unchanged, so shutdown can still be called again with a valid value.
    /// </para>
    /// <para>
    /// Handlers receive a token that is cancelled when <paramref name="timeout"/> elapses. Cancelling it is
    /// only a signal: a handler that ignores the token keeps running after this method throws
    /// <see cref="TimeoutException"/>, and this method does not wait for it. Handlers are never cancelled
    /// by <paramref name="cancellationToken"/>; that token only stops the wait.
    /// </para>
    /// <para>
    /// If a handler throws or faults, this method throws one of the handler exceptions after all handlers
    /// have finished or the timeout has elapsed. Other handler exceptions are not surfaced.
    /// </para>
    /// <para>
    /// Shutdown can only begin once. Calling it again throws <see cref="InvalidOperationException"/>,
    /// even if the first call timed out.
    /// </para>
    /// </remarks>
    /// <param name="timeout">The maximum time to wait for all handlers to complete. Must be positive.</param>
    /// <param name="cancellationToken">Stops the wait for the handlers. Does not cancel the handler tokens.</param>
    /// <returns>A task that completes when all handlers have finished.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeout"/> is zero or negative.</exception>
    /// <exception cref="InvalidOperationException">Shutdown has already begun.</exception>
    /// <exception cref="TimeoutException">The handlers did not complete within <paramref name="timeout"/>.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled while waiting.</exception>
    public async Task ShutdownAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        if (timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(timeout), timeout, GracefulShutdownConstants.NonPositiveTimeoutMessage);
        }

        List<Func<CancellationToken, Task>> snapshot;
        lock (_gate)
        {
            if (_shutdownStarted)
            {
                throw new InvalidOperationException(GracefulShutdownConstants.ShutdownAlreadyStartedMessage);
            }

            _shutdownStarted = true;
            snapshot = [.. _handlersByName.Values];
        }

        // Not disposed on purpose: handlers may still hold the token after WaitAsync gives up on them.
        // The source fires once at the timeout and then releases its timer.
        var timeoutSource = new CancellationTokenSource(timeout);
        var tasks = snapshot.Select(handler => InvokeAsync(handler, timeoutSource.Token)).ToArray();

        await Task.WhenAll(tasks).WaitAsync(timeout, cancellationToken).ConfigureAwait(false);
    }

    private static async Task InvokeAsync(Func<CancellationToken, Task> handler, CancellationToken token)
    {
        // Wrapping in an async method turns synchronous throws from the handler into a faulted task.
        await handler(token).ConfigureAwait(false);
    }
}
