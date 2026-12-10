namespace DotnetServiceScaffold.Presentation.Controllers;

internal static class DockerComposeControllerConstants
{
    /// <summary>
    /// Error message returned when the service name parameter is missing or empty.
    /// </summary>
    public const string ServiceNameRequired = "ServiceName is required.";

    /// <summary>
    /// Error message returned when the image name parameter is missing or empty.
    /// </summary>
    public const string ImageNameRequired = "ImageName is required.";

    /// <summary>
    /// Error message returned when Docker Compose file generation fails unexpectedly.
    /// </summary>
    public const string GenerationFailed = "Failed to generate Docker Compose file.";

    /// <summary>
    /// MIME content type for YAML responses.
    /// </summary>
    public const string YamlContentType = "text/yaml";

    /// <summary>
    /// Default filename used when downloading the generated Docker Compose file.
    /// </summary>
    public const string DefaultFileName = "docker-compose.yml";

    /// <summary>
    /// Route segment for the generate endpoint (POST /api/docker-compose/generate).
    /// </summary>
    public const string GenerateRoute = "generate";

    /// <summary>
    /// Route segment for the download endpoint (GET /api/docker-compose/download).
    /// </summary>
    public const string DownloadRoute = "download";

    /// <summary>
    /// HTTP status code 200 - successful generation or download.
    /// </summary>
    public const int SuccessStatusCode = 200;

    /// <summary>
    /// HTTP status code 400 - invalid request (missing required parameters).
    /// </summary>
    public const int BadRequestStatusCode = 400;

    /// <summary>
    /// HTTP status code 500 - server error during generation.
    /// </summary>
    public const int InternalServerErrorStatusCode = 500;

    /// <summary>
    /// Log message template for successful generation. {ServiceName} is the generated service name.
    /// </summary>
    public const string LogGeneratedMessage = "Generated Docker Compose for service '{ServiceName}'";

    /// <summary>
    /// Log message template for generation errors. {ServiceName} is the service name that failed.
    /// </summary>
    public const string LogErrorGeneratingMessage = "Error generating Docker Compose for '{ServiceName}'";

    /// <summary>
    /// Log message template for download errors. {ServiceName} is the service name being downloaded.
    /// </summary>
    public const string LogErrorDownloadingMessage = "Error creating Docker Compose download for '{ServiceName}'";
}
