namespace DotnetServiceScaffold.Infrastructure.HealthChecks;

/// <summary>
/// Constants for the SQLite health check.
/// </summary>
internal static class SqliteHealthCheckConstants
{
    /// <summary>
    /// The default threshold for degraded disk space in bytes.
    /// </summary>
    public const long DefaultDegradedDiskSpaceThresholdBytes = 512 * 1024 * 1024;

    /// <summary>
    /// The timeout in seconds for the health check.
    /// </summary>
    public const int TimeoutSeconds = 2;

    /// <summary>
    /// The number of bytes in a mebibyte.
    /// </summary>
    public const int BytesPerMebibyte = 1024 * 1024;

    /// <summary>
    /// The buffer size for file streams in bytes.
    /// </summary>
    public const int FileStreamBufferSize = 4096;

    /// <summary>
    /// The indicator for the current directory.
    /// </summary>
    public const string CurrentDirectoryIndicator = ".";

    /// <summary>
    /// The key for checking if a file exists.
    /// </summary>
    public const string FileExistsKey = "fileExists";
}
