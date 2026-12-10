namespace DotnetServiceScaffold.Application.Services;

internal static class IAuditServiceConstants
{
    /// <summary>
    /// The default number of user audit logs to retrieve.
    /// </summary>
    public const int DefaultGetUserAuditLogsCount = 50;

    /// <summary>
    /// The default number of recent logs to retrieve.
    /// </summary>
    public const int DefaultGetRecentLogsCount = 100;

    /// <summary>
    /// The default number of failed actions to retrieve.
    /// </summary>
    public const int DefaultGetFailedActionsCount = 50;

    /// <summary>
    /// The default number of days to keep old logs during cleanup.
    /// </summary>
    public const int DefaultCleanupOldLogsDaysToKeep = 90;
}
