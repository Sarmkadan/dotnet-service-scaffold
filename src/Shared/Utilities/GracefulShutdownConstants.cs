#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

namespace DotnetServiceScaffold.Shared.Utilities;

/// <summary>
/// Messages used by <see cref="GracefulShutdown"/>.
/// </summary>
public static class GracefulShutdownConstants
{
    /// <summary>Message when a handler is registered under a name that is already in use. Format argument: name.</summary>
    public const string DuplicateNameMessageFormat = "A shutdown handler named '{0}' is already registered.";

    /// <summary>Message when the same handler instance is registered twice. Format argument: name.</summary>
    public const string DuplicateHandlerMessageFormat =
        "The handler instance supplied for '{0}' is already registered under another name.";

    /// <summary>Message when a handler is registered after shutdown has begun.</summary>
    public const string RegisterAfterShutdownMessage = "Shutdown handlers cannot be registered after shutdown has begun.";

    /// <summary>Message when shutdown is requested a second time.</summary>
    public const string ShutdownAlreadyStartedMessage = "Shutdown has already begun.";

    /// <summary>Message when the shutdown timeout is zero or negative.</summary>
    public const string NonPositiveTimeoutMessage = "The shutdown timeout must be greater than zero.";
}
