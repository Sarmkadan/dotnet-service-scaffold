// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =====================================================================

# Service Scaffold

[![CI](https://github.com/sarmkadan/dotnet-service-scaffold/actions/workflows/ci.yml/badge.svg)](https://github.com/sarmkadan/dotnet-service-scaffold/actions/workflows/ci.yml)

## Getting Started

This section builds a minimal service on the scaffold's public API:

- The host is ASP.NET Core's `WebApplication`. The scaffold does not define a separate `ServiceHost` type.
- Metrics come from `IMetricsService` / `MetricsService` (singleton). There is no `MetricsCollector` type.
- `HealthCheckService` (`IHealthCheckService`) checks a registered service by its `Guid` ID. "Enabling" it means registering it in DI; it does not run on its own.

### 1. Create the project and add the package

```bash
dotnet new web -o MyService
cd MyService
dotnet add package dotnet-service-scaffold
```

If the package is not yet available on nuget.org, reference the source project instead:

```bash
dotnet add reference ../dotnet-service-scaffold/dotnet-service-scaffold.csproj
```

### 2. Program.cs

Replace the generated `Program.cs` with:

```csharp
using DotnetServiceScaffold.Application.Services;
using DotnetServiceScaffold.Infrastructure.Data;
using DotnetServiceScaffold.Infrastructure.Data.Repository;
using DotnetServiceScaffold.Infrastructure.Metrics;
using DotnetServiceScaffold.Shared.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

// Bind the "ApplicationSettings" section from appsettings.json
builder.Services.AddOptions<DotnetServiceScaffoldOptions>()
    .Bind(builder.Configuration.GetSection("ApplicationSettings"))
    .ValidateOnStart();

// Persistence required by HealthCheckService (SQLite file from ConnectionStrings:DefaultConnection)
builder.Services.AddDbContext<ServiceScaffoldDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("DefaultConnection") ?? "Data Source=scaffold.db"));
builder.Services.AddScoped<IServiceRepository, ServiceRepository>();
builder.Services.AddScoped<IHealthCheckRepository, HealthCheckRepository>();

// Metrics (MetricsService) and health checks (HealthCheckService)
builder.Services.AddSingleton<IMetricsService, MetricsService>();
builder.Services.AddHttpClient<IHealthCheckService, HealthCheckService>();

// Our own background worker
builder.Services.AddHostedService<HeartbeatWorker>();

var app = builder.Build();

// Create the SQLite schema before the worker starts
using (var scope = app.Services.CreateScope())
{
    await scope.ServiceProvider.GetRequiredService<ServiceScaffoldDbContext>().InitializeDatabaseAsync();
}

await app.RunAsync();

public sealed class HeartbeatWorker(
    IMetricsService metrics,
    IOptions<DotnetServiceScaffoldOptions> options,
    ILogger<HeartbeatWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = options.Value.HealthCheckInterval;
        logger.LogInformation("Heartbeat started. Interval: {Interval}s", interval);

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(interval));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            metrics.IncrementCounter("heartbeat_ticks");
            logger.LogInformation("Heartbeat tick");
        }
    }
}
```

### 3. appsettings.json

Place this in the project root. `ApplicationSettings` binds to `DotnetServiceScaffoldOptions`; any property you omit keeps its default.

```json
{
  "Logging": {
    "LogLevel": {
      "Default": "Information",
      "Microsoft.EntityFrameworkCore": "Warning"
    }
  },
  "ConnectionStrings": {
    "DefaultConnection": "Data Source=scaffold.db"
  },
  "ApplicationSettings": {
    "HealthCheckInterval": 5,
    "HealthCheckTimeout": 10,
    "MaxConcurrentHealthChecks": 5
  }
}
```

### Health check and metrics settings

Two sections are bound and validated when the host starts. An invalid value stops startup and the error lists every broken key in that section.

| Key | Type | Default | Rule |
|-----|------|---------|------|
| `HealthCheck:Interval` | duration (`hh:mm:ss`) | `00:01:00` | Must be greater than zero. |
| `HealthCheck:Timeout` | duration (`hh:mm:ss`) | `00:00:10` | Must be less than `HealthCheck:Interval`. |
| `HealthCheck:Endpoint` | string | `/health` | Must start with `/`. |
| `Metrics:Enabled` | bool | `true` | No rule. Port and Prefix are still validated when `false`. |
| `Metrics:Port` | int | `9464` | Must be between 1024 and 65535. |
| `Metrics:Prefix` | string | `scaffold` | Must match `^[a-z_][a-z0-9_]*$` (end anchored with `\z`, so a trailing newline is rejected). |

Durations use the .NET `TimeSpan` format, so write `00:00:30` for 30 seconds. Do not write a bare `30`: `TimeSpan` parses it as 30 days.

```json
{
  "HealthCheck": {
    "Interval": "00:01:00",
    "Timeout": "00:00:10",
    "Endpoint": "/health"
  },
  "Metrics": {
    "Enabled": true,
    "Port": 9464,
    "Prefix": "scaffold"
  }
}
```

Environment variables work too, using `__` as the separator: `HealthCheck__Timeout=00:00:05`.

`HealthCheck` is separate from `ApplicationSettings:HealthCheckInterval` and `ApplicationSettings:HealthCheckTimeout`, which are still read as before. The new sections are validated but not yet read by `HealthCheckService` or `MetricsService`.

### 4. Run

```bash
dotnet run
```

Expected output (captured after deleting `Properties/launchSettings.json`, so the URL is `http://localhost:5000` and the environment is `Production`; timestamps are not printed, and the `Content root path` varies by machine). Stop with Ctrl+C. The first run creates `scaffold.db` in the working directory.

```text
info: DotnetServiceScaffold.Infrastructure.Data.ServiceScaffoldDbContext[0]
      Initializing database schema...
info: DotnetServiceScaffold.Infrastructure.Data.ServiceScaffoldDbContext[0]
      Configuring database model for ServiceScaffoldDbContext
info: DotnetServiceScaffold.Infrastructure.Data.ServiceScaffoldDbContext[0]
      Database schema initialized successfully
info: HeartbeatWorker[0]
      Heartbeat started. Interval: 5s
info: Microsoft.Hosting.Lifetime[14]
      Now listening on: http://localhost:5000
info: Microsoft.Hosting.Lifetime[0]
      Application started. Press Ctrl+C to shut down.
info: Microsoft.Hosting.Lifetime[0]
      Hosting environment: Production
info: Microsoft.Hosting.Lifetime[0]
      Content root path: /path/to/MyService
info: DotnetServiceScaffold.Infrastructure.Metrics.MetricsService[0]
      Starting IncrementCounter for metric heartbeat_ticks with value 1
info: DotnetServiceScaffold.Infrastructure.Metrics.MetricsService[0]
      Finished IncrementCounter for metric heartbeat_ticks
info: HeartbeatWorker[0]
      Heartbeat tick
```

Each further tick repeats the last three lines every 5 seconds.

## Graceful shutdown and health checks

This section covers three things: how long the host waits on shutdown, how a `BackgroundService` should react to the stop signal, and how to add your own `IHealthCheck` to the `/health` endpoint. The last part shows a Dockerfile and Kubernetes manifest whose values match the defaults in the code.

### Shutdown timeout

When the host receives SIGTERM (or Ctrl+C), it cancels the `stoppingToken` of every hosted service and waits up to `HostOptions.ShutdownTimeout` for them to finish. The .NET default is 30 seconds, and the scaffold does not override it. `Program.cs` does not configure `HostOptions`, so `dotnet run` and the container both wait 30 seconds.

To change the timeout, bind the `HostOptions` section explicitly. `appsettings.json` is not bound to `HostOptions` automatically, so the `Configure` call is required:

```csharp
// Program.cs, before builder.Build()
builder.Services.Configure<HostOptions>(builder.Configuration.GetSection("HostOptions"));
```

```json
{
  "HostOptions": {
    "ShutdownTimeout": "00:00:30"
  }
}
```

Keep the container's kill grace period above this value (see [Dockerfile and Kubernetes](#dockerfile-and-kubernetes)). Otherwise the runtime is killed before the host finishes shutting down.

### GracefulShutdown helper

`DotnetServiceScaffold.Shared.Utilities.GracefulShutdown` is a standalone helper for running named cleanup handlers with a single deadline. It is not registered in DI, and `Program.cs` does not call it. Wire it up yourself when you need it.

**Shutdown sequence**

1. At startup, call `Register(name, handler)` for each cleanup action. Each handler receives a `CancellationToken`.
2. When shutdown is requested, call `ShutdownAsync(timeout, ct)` once. This sets `IsShutdownStarted` to `true` and starts every registered handler.
3. All handlers run concurrently. `ShutdownAsync` completes when every handler has finished.

**Ordering guarantees**

- There is no start or completion order. Handlers run concurrently, and a handler must not assume that another one has finished.
- Every handler that was registered before `ShutdownAsync` is started. Registrations made after shutdown begins are rejected with `InvalidOperationException`.
- Shutdown runs at most once per instance. A second call throws `InvalidOperationException`, even if the first call timed out.
- A rejected argument (duplicate name, duplicate handler instance, `null`, or non-positive timeout) leaves the instance unchanged. Shutdown can still be called with a valid timeout.

**Timeout behavior**

- `timeout` starts when `ShutdownAsync` is called. When it elapses, the handler token is cancelled and `ShutdownAsync` throws `TimeoutException`.
- The timeout only signals handlers. A handler that ignores its token keeps running after `TimeoutException` is thrown, and nothing waits for it. Handlers should pass the token to every awaited call so they can stop promptly.
- `cancellationToken` stops only the wait. It throws `OperationCanceledException` and does not cancel the handler tokens.
- If one or more handlers throw, `ShutdownAsync` throws one of their exceptions once they have all finished or the timeout has elapsed. Other exceptions are not surfaced.

```csharp
var shutdown = new GracefulShutdown();
shutdown.Register("cache-flush", ct => cache.FlushAsync(ct));
shutdown.Register("queue-drain", ct => queue.DrainAsync(ct));

try
{
    await shutdown.ShutdownAsync(TimeSpan.FromSeconds(10));
}
catch (TimeoutException)
{
    // Some handlers did not finish in time. They may still be running.
}
```

Pick `timeout` to be less than `HostOptions.ShutdownTimeout`. Otherwise the host can stop before the helper reports a timeout.

### BackgroundService and CancellationToken

Every `BackgroundService` receives `stoppingToken`. Pass it to every awaited call, and end the loop when it is cancelled. The repo's `ServiceHeartbeatBackgroundService` follows this pattern. The example below runs a periodic cleanup and creates a scope per run, because the scaffold's services (including `IHealthCheckService`) are scoped while a hosted service is a singleton.

```csharp
using DotnetServiceScaffold.Application.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

public sealed class HealthResultCleanupService : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<HealthResultCleanupService> _logger;

    public HealthResultCleanupService(IServiceScopeFactory scopeFactory, ILogger<HealthResultCleanupService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var healthChecks = scope.ServiceProvider.GetRequiredService<IHealthCheckService>();

                // CleanupOldResultsAsync has no CancellationToken parameter, so check the token before starting it.
                stoppingToken.ThrowIfCancellationRequested();
                await healthChecks.CleanupOldResultsAsync(daysToKeep: 30);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Health result cleanup failed");
            }

            try
            {
                await Task.Delay(Interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
```

Register it in `Program.cs`:

```csharp
builder.Services.AddHostedService<HealthResultCleanupService>();
```

Rules for a hosted service:

- Do not use `Thread.Sleep`, `.Result`, or `.Wait()`. They block shutdown until `ShutdownTimeout` expires.
- Do not call `Task.Delay(interval)` without the token. Without it, the loop cannot exit until the delay finishes.
- Catch `OperationCanceledException` only where it lets the loop end. Do not swallow it and keep going.

### Custom IHealthCheck

There are two health-check APIs, and they do different things:

- `IHealthCheckService` / `HealthCheckService` (`src/Application/Services/HealthCheckService.cs`) probes a registered service by its `Guid` ID and stores the result. It does not accept `IHealthCheck` instances.
- ASP.NET Core's `AddHealthChecks()` collects `IHealthCheck` instances and serves them from `/health`. Register custom checks here.

Derive from `SafeHealthCheckBase` (`src/Infrastructure/HealthChecks/SafeHealthCheckBase.cs`). It logs exceptions and converts them into an `Unhealthy` result, so exception text is not returned to the client.

```csharp
using DotnetServiceScaffold.Infrastructure.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;

public sealed class DataDirectoryHealthCheck : SafeHealthCheckBase
{
    private const string DataDirectory = "/app/data";

    public DataDirectoryHealthCheck(ILogger<DataDirectoryHealthCheck> logger)
        : base(logger)
    {
    }

    protected override Task<HealthCheckResult> CheckHealthInternalAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        var result = Directory.Exists(DataDirectory)
            ? HealthCheckResult.Healthy("Data directory is present.")
            : HealthCheckResult.Unhealthy("Data directory is missing.");

        return Task.FromResult(result);
    }
}
```

Add it to the existing `AddHealthChecks()` chain in `Program.cs`:

```csharp
builder.Services.AddHealthChecks()
    .AddDbContextCheck<ServiceScaffoldDbContext>(ProgramConstants.DatabaseHealthCheckName)
    .AddCheck<DataDirectoryHealthCheck>("data-directory", tags: [ProgramConstants.SystemTag]);
```

`/health` returns HTTP 503 when any check is `Unhealthy`, and HTTP 200 for `Healthy` or `Degraded`. The response lists each check by name. Tags are recorded but not yet used to filter the response: `/health` runs every registered check, including those tagged `live`.

### Dockerfile and Kubernetes

Values that must agree with the code:

| Setting | Value | Source |
|---|---|---|
| Shutdown timeout | 30 s | .NET `HostOptions.ShutdownTimeout` default |
| Stop signal | `SIGTERM` | Docker/Kubernetes default; the app handles it by default |
| Grace period | 35 s | Must exceed the 30 s shutdown timeout |
| Health endpoint | `/health` on port 8080 | `ProgramConstants.HealthRoute`, `ASPNETCORE_URLS` |
| Probe interval / timeout / retries / start | 30 s / 3 s / 3 / 10 s | Dockerfile `HEALTHCHECK` |

Dockerfile (the repo's `Dockerfile` already uses exec-form `ENTRYPOINT`, so `dotnet` is PID 1 and receives SIGTERM directly):

```dockerfile
EXPOSE 8080

# SIGTERM is the default; it is set explicitly so the shutdown contract is visible in the image.
STOPSIGNAL SIGTERM

HEALTHCHECK --interval=30s --timeout=3s --start-period=10s --retries=3 \
    CMD curl -f http://localhost:8080/health || exit 1

ENTRYPOINT ["dotnet", "dotnet-service-scaffold.dll"]
```

Run it with a localhost-only port and a 35-second stop timeout. Docker's default `docker stop` waits only 10 seconds before killing the container.

```bash
docker build -t dotnet-scaffold:latest .
docker run --rm --stop-timeout 35 -p 127.0.0.1:8080:8080 dotnet-scaffold:latest
```

For Compose, set `stop_grace_period: 35s` on the service. Also use `127.0.0.1:8080:8080`, because the repo's `docker-compose.yml` publishes `8080:8080` on all interfaces.

Kubernetes Deployment (the Dockerfile `HEALTHCHECK` is ignored by Kubernetes, so the probes are declared here):

```yaml
apiVersion: apps/v1
kind: Deployment
metadata:
  name: dotnet-service-scaffold
spec:
  replicas: 1
  selector:
    matchLabels:
      app: dotnet-service-scaffold
  template:
    metadata:
      labels:
        app: dotnet-service-scaffold
    spec:
      # Kubernetes default is 30 s, which equals ShutdownTimeout and would race with SIGKILL.
      terminationGracePeriodSeconds: 35
      containers:
        - name: dotnet-service-scaffold
          image: dotnet-scaffold:latest
          ports:
            - name: http
              containerPort: 8080
          readinessProbe:
            httpGet:
              path: /health
              port: http
            initialDelaySeconds: 10   # Dockerfile --start-period
            periodSeconds: 30         # Dockerfile --interval
            timeoutSeconds: 3         # Dockerfile --timeout
            failureThreshold: 3       # Dockerfile --retries
          livenessProbe:
            httpGet:
              path: /health
              port: http
            initialDelaySeconds: 10
            periodSeconds: 30
            timeoutSeconds: 3
            failureThreshold: 3
```

Both probes call `/health`, which runs every check. A database outage therefore makes the liveness probe fail and restarts the pod. Keep this in mind before tuning liveness separately; the `live` tag is not yet wired to a separate endpoint.

## CsvResponseFormatterTests

The `CsvResponseFormatterTests` class verifies that CSV formatting handles object collections, single objects, empty or null input, null property values, and characters that require escaping. Its public `Id`, `Name`, and `Value` properties can also hold representative fixture data while the asynchronous test methods exercise the formatter's expected output.

### Usage Example

```csharp
using DotnetServiceScaffold.Tests;

var tests = new CsvResponseFormatterTests
{
    Id = 42,
    Name = "Quarterly report",
    Value = 1250.75
};

await tests.FormatAsync_SimpleObjectList_ReturnsCorrectCsv();
await tests.FormatAsync_EmptyCollection_ReturnsEmptyString();
await tests.FormatAsync_NullPropertyValues_HandlesCorrectly();
await tests.FormatAsync_NullInput_ReturnsEmptyString();
await tests.FormatAsync_SingleObject_ReturnsHeaderAndOneRow();
```

## InMemoryCacheServiceTests

The `InMemoryCacheServiceTests` class verifies the in-memory cache service's storage, retrieval, expiration, existence checks, removal, clearing, and get-or-set behavior. It also covers null and empty inputs, pattern-based removal, cache factory invocation, and resource cleanup through `Dispose`.

### Usage Example

```csharp
using DotnetServiceScaffold.Tests.Infrastructure.Caching;

using var tests = new InMemoryCacheServiceTests();

await tests.SetAsync_GetAsync_ReturnsStoredValue();
await tests.GetAsync_NonExistentKey_ReturnsNull();
await tests.ExistsAsync_KeyBehavior_ReturnsCorrectResult();
await tests.RemoveAsync_RemovesEntryFromCache();
await tests.ClearAsync_RemovesAllEntries();
await tests.GetOrSetAsync_CacheMiss_CallsFactoryAndCachesResult();
```

## Architecture

A service-registry / health-monitoring API: ASP.NET Core + EF Core (SQLite, WAL), Serilog, API-key authentication, in-process Prometheus-format metrics. Single project with layered folders (`src/Domain`, `src/Application`, `src/Infrastructure`, `src/Presentation`, `src/Shared`), plus xUnit tests and BenchmarkDotNet benchmarks. Entry point is `Program.cs`; several components (rate limiting, caching, service discovery, service mesh) are opt-in via extension methods rather than wired by default.

## HealthCheckMonitorExample

The `HealthCheckMonitorExample` class demonstrates how to implement continuous service health monitoring. It provides functionality to perform health checks, retrieve historical data, identify failure patterns, and generate comprehensive reports, which can be used to build reliable alerting and observability pipelines.

### Usage Example

```csharp
using System;
using System.Threading.Tasks;

// Initialize the monitor with your API key and service base URL
var monitor = new HealthCheckMonitorExample("sk_live_your_api_key_here", "http://localhost:5000");
var serviceId = "svc-12345678";

// Perform a single health check
var (status, responseTime) = await monitor.CheckServiceHealthAsync(serviceId);
Console.WriteLine($"Service Status: {status}, Response Time: {responseTime}ms");

// Retrieve and analyze health trends over the last 7 days
var history = await monitor.GetHealthHistoryAsync(serviceId, days: 7);
monitor.AnalyzeTrends(history);

// Get a list of recent failures
var failures = await monitor.GetFailuresAsync(serviceId, limit: 10);
foreach (var failure in failures)
{
    Console.WriteLine($"Failure at {failure.CheckedAt}: {failure.Message} (Status: {failure.StatusCode})");
}

// Generate a comprehensive health report
var report = await monitor.GenerateHealthReportAsync("UserService", serviceId);
Console.WriteLine(report);

// Start continuous monitoring (interval of 60 seconds)
// await monitor.MonitorServiceAsync("UserService", serviceId, intervalSeconds: 60);
```

## ErrorHandlingMiddlewareTests

The `ErrorHandlingMiddlewareTests` class provides comprehensive unit tests for the `ErrorHandlingMiddleware` class, verifying that the middleware correctly intercepts and handles various exceptions during request processing. These tests ensure that the middleware appropriately catches specific exception types—such as `ServiceScaffoldException`, `ArgumentNullException`, `ArgumentException`, `InvalidOperationException`, and `KeyNotFoundException`—and returns the expected HTTP status codes (500, 400, 409, 404), while also validating that generic exceptions return a generic message in production environments.

### Usage Examples

```csharp
using System.Threading.Tasks;
using DotnetServiceScaffold.Presentation.Middleware;
using Xunit;

// Arrange: Initialize middleware tests
var tests = new ErrorHandlingMiddlewareTests();

// Act & Assert: Verify correct status code mapping for various exceptions
await tests.InvokeAsync_ShouldCatchGenericExceptionAndReturn500();
await tests.InvokeAsync_ShouldCatchServiceScaffoldExceptionAndReturn400();
await tests.InvokeAsync_ShouldCatchArgumentNullExceptionAndReturn400();
await tests.InvokeAsync_ShouldCatchArgumentExceptionAndReturn400();
await tests.InvokeAsync_ShouldCatchInvalidOperationExceptionAndReturn409();
await tests.InvokeAsync_ShouldCatchKeyNotFoundExceptionAndReturn404();

// Verify generic message handling in production scenario
await tests.InvokeAsync_ShouldReturnGenericMessageInProduction();
```

## DeploymentConfigurationTests

The `DeploymentConfigurationTests` class provides comprehensive unit tests for the `DeploymentConfiguration` class, ensuring that infrastructure deployment artifacts—such as systemd service units, Caddy reverse proxy configurations, environment files, and deployment guides—are generated correctly with expected security settings and configuration values. These tests validate the integrity of the infrastructure-as-code generation logic, confirming that all generated files adhere to required production standards.

### Usage Examples

```csharp
using DotnetServiceScaffold.Infrastructure.Configuration;
using DotnetServiceScaffold.Tests.Infrastructure.Configuration;
using Xunit;

// Arrange: Initialize DeploymentOptions with test settings
var options = new DeploymentOptions
{
    ServiceName = "my-service",
    ServiceDescription = "A production .NET service",
    ServiceUser = "serviceuser",
    ApplicationPath = "/app/my-service",
    DataPath = "/var/lib/my-service",
    LogPath = "/var/log/my-service",
    ServerDomain = "my-app.com",
    ApplicationPort = 5000,
    DotnetPath = "/usr/bin/dotnet",
    ServiceVersion = "1.0.0"
};

// Generate and verify systemd service unit
var unitFile = DeploymentConfiguration.GenerateSystemdServiceUnit(options);
Assert.Contains("Description=A production .NET service", unitFile);
Assert.Contains("NoNewPrivileges=true", unitFile);

// Generate and verify Caddy configuration
var caddyConfig = DeploymentConfiguration.GenerateCaddyConfiguration(options);
Assert.Contains("my-app.com {", caddyConfig);
Assert.Contains("interval 30s", caddyConfig);

// Generate and verify environment file
var envFile = DeploymentConfiguration.GenerateEnvironmentFile(options);
Assert.Contains("ASPNETCORE_ENVIRONMENT=Production", envFile);
Assert.Contains("SERVICE_NAME=my-service", envFile);

// Generate and verify deployment guide
var guide = DeploymentConfiguration.GenerateDeploymentGuide(options);
Assert.Contains("# Deployment Guide for my-service", guide);
Assert.Contains("sudo useradd -r -s /bin/false serviceuser", guide);
```

## DockerComposeGenerator

`DockerComposeGenerator` creates Docker Compose YAML for the application service. The generated configuration includes port mapping, ASP.NET Core settings, a `/health` health check, resource limits, named volumes, and an isolated bridge network. It can also add Caddy as a reverse proxy, Redis as a cache, and a commented Prometheus scrape configuration. Use `Generate` to return the YAML as a string or `WriteToFileAsync` to write it to disk.

### Options

| Option | Default | Purpose |
| --- | --- | --- |
| `ServiceName` | `app` | Names the application service, container, and bridge network. |
| `ImageName` | `dotnet-service-scaffold:latest` | Selects the application container image. |
| `HostPort` | `5000` | Sets the host port mapped to the application. |
| `ContainerPort` | `5000` | Sets the application port inside the container and the health-check target. |
| `Environment` | `Production` | Sets `ASPNETCORE_ENVIRONMENT`. |
| `ConnectionString` | `Data Source=/app/data/scaffold.db` | Sets `ConnectionStrings__DefaultConnection`. |
| `EnvironmentVariables` | Empty | Adds application environment variables. |
| `Volumes` | `app-data:/app/data`, `app-logs:/app/logs` | Defines named volumes and their container mount paths. |
| `IncludeCaddy` | `false` | Adds a Caddy reverse-proxy service and its data/config volumes. |
| `CaddyDomain` | `null` | Sets Caddy's `APP_DOMAIN`; blank values fall back to `localhost`. |
| `IncludePrometheus` | `false` | Appends a commented Prometheus scrape configuration targeting `/metrics`. |
| `IncludeRedis` | `false` | Adds a Redis service and persistent data volume. |
| `CpuLimit` | `1` | Sets the application container CPU limit. |
| `MemoryLimit` | `512M` | Sets the application container memory limit. |

### Usage Example

```csharp
using DotnetServiceScaffold.Infrastructure.DockerCompose;
using Microsoft.Extensions.Logging;

using var loggerFactory = LoggerFactory.Create(builder => builder.AddConsole());
var logger = loggerFactory.CreateLogger<DockerComposeGenerator>();
var generator = new DockerComposeGenerator(logger);

var options = new DockerComposeOptions
{
    ServiceName = "my-api",
    ImageName = "my-api:1.0",
    HostPort = 8080,
    ContainerPort = 8080,
    Environment = "Production",
    IncludeCaddy = true,
    CaddyDomain = "api.example.com",
    IncludeRedis = true,
    IncludePrometheus = true,
    CpuLimit = "1",
    MemoryLimit = "512M",
    EnvironmentVariables = new Dictionary<string, string>
    {
        ["Redis__ConnectionString"] = "redis:6379"
    }
};

var yaml = generator.Generate(options);
Console.WriteLine(yaml);

await generator.WriteToFileAsync(options, "docker-compose.yml");
```

## JsonResponseFormatterExtensions

The `JsonResponseFormatterExtensions` class provides extension methods for the `JsonResponseFormatter` that add convenience helpers while preserving the original formatter's behavior and configuration. These extensions enable synchronous formatting, safe formatting attempts, custom serialization options, media type validation, and discovery of supported media type patterns.

### Usage Examples

```csharp
using System;
using System.Text.Json;
using DotnetServiceScaffold.Infrastructure.Formatting;

// Initialize the JSON response formatter
var formatter = new JsonResponseFormatter();

// Format data synchronously (blocks on the async implementation)
var userData = new { Name = "John Doe", Email = "john@example.com", Age = 30 };
string jsonOutput = formatter.Format(userData);
Console.WriteLine(jsonOutput);
// Output: {"Name":"John Doe","Email":"john@example.com","Age":30}

// Safely attempt formatting without throwing exceptions
if (formatter.TryFormat(userData, out string? safeOutput))
{
    Console.WriteLine("Successfully formatted: " + safeOutput);
}
else
{
    Console.WriteLine("Failed to format data");
}

// Format with custom JsonSerializerOptions for specific formatting requirements
var options = new JsonSerializerOptions
{
    WriteIndented = true,
    PropertyNamingPolicy = JsonNamingPolicy.CamelCase
};
string formattedWithOptions = formatter.FormatWithOptions(userData, options);
Console.WriteLine(formattedWithOptions);
// Output with indentation and camelCase property names

// Validate that a media type can be formatted before attempting to use it
try
{
    formatter.EnsureCanFormat("application/json");
    Console.WriteLine("Media type is supported");
}
catch (InvalidOperationException ex)
{
    Console.WriteLine("Unsupported media type: " + ex.Message);
}

// Get all supported media type patterns
var supportedPatterns = formatter.GetSupportedMediaTypePatterns();
Console.WriteLine("Supported patterns:");
foreach (var pattern in supportedPatterns)
{
    Console.WriteLine("- " + pattern);
}
// Output: Supported patterns:
// - application/json
// - application/json+*
// - *+json
```

## BasicServiceSetupExample

The `BasicServiceSetupExample` class demonstrates how to programmatically register and manage services within the scaffold system. It utilizes the API client to handle service lifecycle operations such as registration, enabling/disabling monitoring, listing services, and retrieving detailed status information for specific services.

### Usage Examples

```csharp
using System;
using System.Threading.Tasks;

// Initialize the example with your API key
var example = new BasicServiceSetupExample("sk_live_your_api_key_here");

// Register a new service
var serviceId = await example.RegisterServiceAsync(
    name: "user-api",
    description: "User authentication API",
    healthCheckUrl: "https://api.example.com/health",
    ownerId: "user-1234");

// List registered services
await example.ListServicesAsync();

// Get detailed information about the registered service
await example.GetServiceDetailsAsync(serviceId);

// Disable monitoring for the service
await example.DisableServiceAsync(serviceId);

// Re-enable service monitoring
await example.EnableServiceAsync(serviceId);
```

## Result

The `Result` type is a discriminated union pattern for handling success/failure scenarios in a functional style. It provides a type-safe way to represent operations that may fail without throwing exceptions, enabling better error handling through the type system. The pattern includes both non-generic (`Result`) and generic (`Result<T>`) variants, allowing you to carry successful values or error information throughout your application.

### Usage Examples

```csharp
// Create a successful result
var successResult = Result.Success();
Console.WriteLine(successResult.IsSuccess); // true

// Create a failed result with error message
var failureResult = Result.Failure("Invalid input data");
Console.WriteLine(failureResult.IsSuccess); // false
Console.WriteLine(failureResult.ErrorMessage); // "Invalid input data"

// Create a failed result with error code
var errorResult = Result.Failure("Database connection failed", "DB001");
Console.WriteLine(errorResult.ErrorCode); // "DB001"

// Work with generic Result<T>
Result<string> stringResult = Result.Success("Hello, World!");
if (stringResult.IsSuccess)
{
    Console.WriteLine(stringResult.Value); // "Hello, World!"
}

// Handle failure case
Result<int> numberResult = Result.Failure<int>("Invalid number format");
if (!numberResult.IsSuccess)
{
    Console.WriteLine(numberResult.ErrorMessage); // "Invalid number format"
}

// Use IfSuccess/IfFailure for side effects
Result.Success()
    .IfSuccess(() => Console.WriteLine("Operation completed successfully"))
    .IfFailure(error => Console.WriteLine($"Failed: {error}"));

// Chain operations using Map (non-generic)
var mappedResult = Result.Success()
    .Map(() => 42)
    .Map(value => value * 2);

// Chain operations using Map with generic Result<T>
Result<int> chainedResult = Result.Success(10)
    .Map(value => value + 5);
if (chainedResult.IsSuccess)
{
    Console.WriteLine(chainedResult.Value); // 15
}
```

## ResultValidation

The `ResultValidation` class provides validation helpers for `Result` and `Result<T>` types. It validates business rules, null/empty values, and domain constraints, ensuring result instances meet expected invariants before use in business logic.

### Usage Examples

```csharp
using System;
using DotnetServiceScaffold.Shared.Models;

// Validate a successful result - should pass validation
var validResult = Result.Success("Valid data");
var validationErrors = ResultValidation.Validate(validResult);
Console.WriteLine($"Valid result has {validationErrors.Count} errors"); // 0

// Validate a failed result with missing error message - should fail validation
var invalidResult = Result.Failure("error_code");
var invalidErrors = ResultValidation.Validate(invalidResult);
Console.WriteLine($"Invalid result has {invalidErrors.Count} errors"); // 1
Console.WriteLine(string.Join(", ", invalidErrors));
// "Failed result must have a non-empty ErrorMessage."

// Validate a failed result with missing error code - should fail validation
var errorCodeMissing = Result.Failure("Error message without code");
errorCodeMissing = Result.Failure(errorCodeMissing.ErrorMessage); // Ensure error code is null
var codeErrors = ResultValidation.Validate(errorCodeMissing);
Console.WriteLine($"Result with missing error code has {codeErrors.Count} errors"); // 1
Console.WriteLine(string.Join(", ", codeErrors));
// "Failed result must have a non-null ErrorCode."

// Use IsValid for quick validation checks
bool isValid = ResultValidation.IsValid(Result.Success(42));
Console.WriteLine(isValid); // true

bool isInvalid = ResultValidation.IsValid(Result.Failure("error_code"));
Console.WriteLine(isInvalid); // false

// Use EnsureValid to throw exception on invalid result
try
{
    Result.Failure("error_code").EnsureValid();
}
catch (ArgumentException ex)
{
    Console.WriteLine(ex.Message);
    // "Result validation failed:\n- Failed result must have a non-empty ErrorMessage."
}

// Validate generic Result<T> with successful value
Result<int> validNumber = Result.Success(100);
var numberErrors = ResultValidation.Validate(validNumber);
Console.WriteLine($"Valid number result has {numberErrors.Count} errors"); // 0

// Validate generic Result<T> with successful value that has default value - should fail
Result<int> defaultValue = Result.Success(default(int));
var defaultErrors = ResultValidation.Validate(defaultValue);
Console.WriteLine($"Default value result has {defaultErrors.Count} errors"); // 1
Console.WriteLine(string.Join(", ", defaultErrors));
// "Successful result must not contain default value of type Int32."

// Validate generic Result<T> with successful null string - allowed
Result<string> nullString = Result.Success<string>(null);
var nullStringErrors = ResultValidation.Validate(nullString);
Console.WriteLine($"Null string result has {nullStringErrors.Count} errors"); // 0

// Validate generic Result<T> with successful empty string - should fail
Result<string> emptyString = Result.Success("");
var emptyStringErrors = ResultValidation.Validate(emptyString);
Console.WriteLine($"Empty string result has {emptyStringErrors.Count} errors"); // 1
Console.WriteLine(string.Join(", ", emptyStringErrors));
// "Successful result with string value must not be empty or whitespace."
```

## ServiceRegistration

The `ServiceRegistration` class represents a registered service that is monitored and managed by the scaffold system. It tracks service metadata, health status, metrics, and events, enabling comprehensive service lifecycle management including health checks, performance monitoring, and operational status tracking.

### Usage Examples

```csharp
using System;
using DotnetServiceScaffold.Domain.Models;
using DotnetServiceScaffold.Domain.Enums;

// Create a new service registration for a production API service
var apiService = new ServiceRegistration
{
    Id = Guid.NewGuid(),
    ServiceName = "user-api",
    Description = "User management and authentication API service",
    HealthCheckUrl = "https://api.example.com/health",
    Version = "2.1.0",
    Endpoint = "https://api.example.com",
    Status = ServiceStatus.Healthy,
    OwnerId = Guid.Parse("550e8400-e29b-41d4-a716-446655440000"),
    HealthCheckIntervalSeconds = 30,
    TimeoutSeconds = 5,
    IsEnabled = true,
    SystemdServiceName = "user-api.service"
};

// Validate the service configuration
bool isValid = apiService.IsValid();
Console.WriteLine($"Service configuration valid: {isValid}");

// Record a successful health check
apiService.RecordSuccessfulHealthCheck();
Console.WriteLine($"Service status: {apiService.Status}");
Console.WriteLine($"Success rate: {apiService.GetSuccessRate()}%");
Console.WriteLine($"Last health check: {apiService.LastHealthCheckAt}");

// Record metrics and track requests
apiService.TotalRequests++;
apiService.SuccessfulRequests++;

// Record a failed health check (after 3 failures, status becomes Unhealthy)
apiService.RecordFailedHealthCheck();
Console.WriteLine($"Consecutive failures: {apiService.ConsecutiveFailures}");
Console.WriteLine($"Service status after failure: {apiService.Status}");

// Disable the service for maintenance
apiService.Disable("Scheduled maintenance window");
Console.WriteLine($"Service enabled: {apiService.IsEnabled}");
Console.WriteLine($"Service status: {apiService.Status}");

// Re-enable the service after maintenance
apiService.Enable();
Console.WriteLine($"Service enabled after re-enable: {apiService.IsEnabled}");
Console.WriteLine($"Consecutive failures reset: {apiService.ConsecutiveFailures}");
```

## DateTimeUtilityValidation

The `DateTimeUtilityValidation` class provides validation helpers for date/time values and operations. It validates DateTime values and parameters used with `DateTimeUtility` methods, ensuring proper date formats, valid ranges, and business rule compliance for age calculations and temporal comparisons.

### Usage Examples

```csharp
using System;
using DotnetServiceScaffold.Shared.Utilities;

// Validate a DateTime value
var errors = DateTimeUtilityValidation.ValidateDateTime(DateTime.UtcNow);
if (errors.Count > 0)
{
    Console.WriteLine("Validation errors:");
    foreach (var error in errors)
    {
        Console.WriteLine($"- {error}");
    }
}

// Validate a nullable DateTime
DateTime? nullableDate = DateTime.Now;
var nullableErrors = DateTimeUtilityValidation.ValidateDateTime(nullableDate);

// Validate a birth date
var birthDate = new DateTime(1990, 5, 15);
var birthErrors = DateTimeUtilityValidation.ValidateBirthDate(birthDate);
if (DateTimeUtilityValidation.IsValidBirthDate(birthDate))
{
    var age = DateTimeUtility.CalculateAge(birthDate);
    Console.WriteLine($"Age: {age}");
}

// Validate an ISO 8601 duration string
var durationErrors = DateTimeUtilityValidation.ValidateDuration("P3DT4H5M6S");
if (DateTimeUtilityValidation.IsValidDuration("PT2H30M"))
{
    var duration = DateTimeUtility.ParseIsoDuration("PT2H30M");
    Console.WriteLine($"Duration: {duration.TotalHours} hours");
}

// Use Ensure methods to throw exceptions on validation failure
try
{
    DateTimeUtilityValidation.EnsureValidDateTime(DateTime.MinValue);
}
catch (ArgumentException ex)
{
    Console.WriteLine($"Validation failed: {ex.Message}");
}

// Validate a reference date
var referenceDate = DateTime.UtcNow.AddDays(-7);
var refErrors = DateTimeUtilityValidation.ValidateReferenceDate(referenceDate);

## HttpUtilityValidation

Provides validation helpers for HTTP-related values such as Basic authentication credentials, bearer tokens, status codes, URLs, paths, query parameters, content types, headers, and retry attempts. Each validation method returns a list of validation problems or an empty list if the input is valid. Convenience methods like `IsValidBasicAuth` and `EnsureValidBasicAuth` provide boolean checks and exception-throwing variants respectively.

### Usage Examples

```csharp
using System;
using System.Collections.Generic;
using DotnetServiceScaffold.Shared.Utilities;

// Validate Basic authentication credentials
var authProblems = HttpUtilityValidation.ValidateBasicAuth("user", "pass123");
if (authProblems.Count == 0)
{
    Console.WriteLine("Credentials are valid for Basic authentication");
}

// Validate a bearer token
var bearerProblems = HttpUtilityValidation.ValidateBearerToken(
    "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiIxMjM0NTY3ODkwIiwibmFtZSI6IkpvaG4gRG9lIiwiaWF0IjoxNTE2MjM5MDIyfQ.SflKxwRJSMeKKF2QT4fwpMeJf36POk6yJV_adQssw5c"
);
if (HttpUtilityValidation.IsValidBearerToken("token123"))
{
    Console.WriteLine("Token format is valid");
}

// Validate HTTP status code
var statusProblems = HttpUtilityValidation.ValidateStatusCode(200);
if (HttpUtilityValidation.IsValidStatusCode(404))
{
    Console.WriteLine("Status code 404 is valid");
}

// Validate base URL
var urlProblems = HttpUtilityValidation.ValidateBaseUrl("https://api.example.com");
if (HttpUtilityValidation.IsValidBaseUrl("https://example.com"))
{
    Console.WriteLine("Base URL is valid");
}

// Validate path
var pathProblems = HttpUtilityValidation.ValidatePath("/api/v1/users");
if (HttpUtilityValidation.IsValidPath("/valid/path"))
{
    Console.WriteLine("Path is valid");
}

// Validate query parameters
var queryParams = new Dictionary<string, string> { { "page", "1" }, { "limit", "10" } };
var queryProblems = HttpUtilityValidation.ValidateQueryParameters(queryParams);
if (HttpUtilityValidation.IsValidQueryParameters(queryParams))
{
    Console.WriteLine("Query parameters are valid");
}

// Validate Content-Type header
var contentTypeProblems = HttpUtilityValidation.ValidateContentType("application/json");
if (HttpUtilityValidation.IsValidContentType("text/plain"))
{
    Console.WriteLine("Content-Type is valid");
}

// Validate header
var headerProblems = HttpUtilityValidation.ValidateHeader("Authorization: Bearer token");
if (HttpUtilityValidation.IsValidHeader("X-Custom-Header: value"))
{
    Console.WriteLine("Header is valid");
}

// Validate retry attempt
var retryProblems = HttpUtilityValidation.ValidateRetryAttempt(3);
if (HttpUtilityValidation.IsValidRetryAttempt(5))
{
    Console.WriteLine("Retry attempt is valid");
}

// Use Ensure methods to throw exceptions on validation failure
try
{
    HttpUtilityValidation.EnsureValidBasicAuth("user:with:colon", "password");
}
catch (ArgumentException ex)
{
    Console.WriteLine($"Validation failed: {ex.Message}");
}

## CollectionUtilityValidation

The `CollectionUtilityValidation` class provides validation helpers for collection operations. It validates parameters and constraints for `CollectionUtility` operations, ensuring correct usage and preventing runtime errors from invalid collection inputs.

### Usage Examples

```csharp
using System;
using System.Collections.Generic;
using System.Linq;
using DotnetServiceScaffold.Shared.Utilities;

// Validate a collection with batch size
var numbers = new List<int> { 1, 2, 3, 4, 5 };
var batchErrors = CollectionUtilityValidation.Validate(numbers, batchSize: 2);
if (batchErrors.Count == 0)
{
    var batches = CollectionUtility.Batch(numbers, 2);
    Console.WriteLine($"Created {batches.Count()} batches");
}

// Validate two collections for comparison operations
var collection1 = new List<string> { "a", "b", "c" };
var collection2 = new List<string> { "x", "y", "z" };
var comparisonErrors = CollectionUtilityValidation.Validate(collection1, collection2);
if (CollectionUtilityValidation.IsValid(collection1, collection2))
{
    var intersection = CollectionUtility.Intersect(collection1, collection2);
    Console.WriteLine($"Intersection count: {intersection.Count()}");
}

// Validate a collection with a predicate
var evenNumbers = new List<int> { 2, 4, 6, 8 };
var predicateErrors = CollectionUtilityValidation.Validate(evenNumbers, x => x % 2 == 0);
if (CollectionUtilityValidation.IsValid(evenNumbers, x => x > 0))
{
    var filtered = CollectionUtility.Where(evenNumbers, x => x > 3);
    Console.WriteLine($"Filtered count: {filtered.Count()}");
}

// Validate a collection with key selector
var people = new List<Person> 
{
    new Person { Id = 1, Name = "Alice" },
    new Person { Id = 2, Name = "Bob" }
};
var keyErrors = CollectionUtilityValidation.Validate(people, p => p.Id);
if (CollectionUtilityValidation.IsValid(people, p => p.Name))
{
    var grouped = CollectionUtility.GroupBy(people, p => p.Name);
    Console.WriteLine($"Group count: {grouped.Count()}");
}

// Use Ensure methods to throw exceptions on validation failure
try
{
    CollectionUtilityValidation.EnsureValid((IEnumerable<int>)null, batchSize: 1);
}
catch (ArgumentException ex)
{
    Console.WriteLine($"Validation failed: {ex.Message}");
}

// Validate chunk operations
var chunkErrors = CollectionUtilityValidation.Validate(numbers, chunkSize: 3, isChunkValidation: true);
if (CollectionUtilityValidation.IsValid(numbers, chunkSize: 3, isChunkValidation: true))
{
    var chunks = CollectionUtility.Chunk(numbers, 3);
    Console.WriteLine($"Created {chunks.Count()} chunks");
}

// Example Person class for key selector usage
public class Person
{
    public int Id { get; set; }
    public string Name { get; set; }
}
```
```

## ServiceController

The `ServiceController` provides API endpoints for service registration and management. It enables registering new services for monitoring, retrieving service information, listing all registered services, managing services by owner, and handling service lifecycle operations including enabling, disabling, and health monitoring. The controller handles validation errors, service not found scenarios, and provides appropriate HTTP status codes for all operations.

### Usage Examples

```csharp
using System;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using DotnetServiceScaffold.Presentation.Controllers;

// Initialize HTTP client with authentication
var httpClient = new HttpClient();
httpClient.BaseAddress = new Uri("https://api.example.com");
httpClient.DefaultRequestHeaders.Authorization = 
    new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "your-auth-token-here");

// Register a new service for monitoring
var registerResponse = await httpClient.PostAsJsonAsync("/api/service/register", new RegisterServiceRequest(
    ServiceName = "user-api",
    Endpoint = "https://api.example.com",
    HealthCheckUrl = "https://api.example.com/health",
    OwnerId = Guid.Parse("550e8400-e29b-41d4-a716-446655440000")
));

if (registerResponse.IsSuccessStatusCode)
{
    var registerResult = await registerResponse.Content.ReadFromJsonAsync<RegisterServiceResponse>();
    Console.WriteLine($"Service registered successfully: {registerResult?.Data?.ServiceName} (ID: {registerResult?.Data?.Id})");
}

// Retrieve service information by ID
var serviceId = Guid.Parse("550e8400-e29b-41d4-a716-446655440000");
var getResponse = await httpClient.GetAsync($"/api/service/{serviceId}");

if (getResponse.IsSuccessStatusCode)
{
    var getResult = await getResponse.Content.ReadFromJsonAsync<GetServiceResponse>();
    Console.WriteLine($"Service status: {getResult?.Data?.Status}");
    Console.WriteLine($"Success rate: {getResult?.Data?.SuccessRate}");
    Console.WriteLine($"Version: {getResult?.Data?.Version}");
}

// List all registered services
var listResponse = await httpClient.GetAsync("/api/service");

if (listResponse.IsSuccessStatusCode)
{
    var listResult = await listResponse.Content.ReadFromJsonAsync<ListServicesResponse>();
    Console.WriteLine($"Total services: {listResult?.Count}");
    foreach (var service in listResult?.Data ?? new List<ServiceData>())
    {
        Console.WriteLine($"- {service.ServiceName} ({service.Status}, Enabled: {service.IsEnabled})");
    }
}

// Get services owned by a specific user
var ownerId = Guid.Parse("550e8400-e29b-41d4-a716-446655440000");
var ownerResponse = await httpClient.GetAsync($"/api/service/owner/{ownerId}");

if (ownerResponse.IsSuccessStatusCode)
{
    var ownerResult = await ownerResponse.Content.ReadFromJsonAsync<GetServicesByOwnerResponse>();
    Console.WriteLine($"Owner has {ownerResult?.Count} services");
}

// Disable a service for maintenance
var disableResponse = await httpClient.PostAsJsonAsync($"/api/service/{serviceId}/disable", new DisableServiceRequest(
    Reason = "Scheduled maintenance window"
));

if (disableResponse.IsSuccessStatusCode)
{
    var disableResult = await disableResponse.Content.ReadFromJsonAsync<DisableServiceResponse>();
    Console.WriteLine($"Service disabled: {disableResult?.Data?.ServiceName}");
}

// Re-enable a previously disabled service
var enableResponse = await httpClient.PostAsync($"/api/service/{serviceId}/enable", null);

if (enableResponse.IsSuccessStatusCode)
{
    var enableResult = await enableResponse.Content.ReadFromJsonAsync<EnableServiceResponse>();
    Console.WriteLine($"Service re-enabled: {enableResult?.Data?.ServiceName}");
}

// Get unhealthy services that need attention
var unhealthyResponse = await httpClient.GetAsync("/api/service/health/unhealthy");

if (unhealthyResponse.IsSuccessStatusCode)
{
    var unhealthyResult = await unhealthyResponse.Content.ReadFromJsonAsync<GetUnhealthyServicesResponse>();
    Console.WriteLine($"Found {unhealthyResult?.Count} unhealthy services");
    foreach (var service in unhealthyResult?.Data ?? new List<UnhealthyServiceData>())
    {
        Console.WriteLine($"- {service.ServiceName}: {service.Status} ({service.ConsecutiveFailures} failures)");
    }
}

// Define response types for deserialization
public record RegisterServiceRequest(string ServiceName, string Endpoint, string HealthCheckUrl, Guid OwnerId);
public record RegisterServiceResponse(bool Success, ServiceData? Data);

public record GetServiceResponse(bool Success, ServiceDetailsData? Data);
public record ServiceDetailsData(
    Guid Id,
    string ServiceName,
    string Endpoint,
    string Status,
    string Version,
    bool IsEnabled,
    string SuccessRate,
    DateTime LastHealthCheckAt,
    DateTime CreatedAt
);

public record ListServicesResponse(bool Success, int Count, List<ServiceData>? Data);
public record ServiceData(Guid Id, string ServiceName, string Status, bool IsEnabled, DateTime CreatedAt);

public record GetServicesByOwnerResponse(bool Success, int Count, List<ServiceData>? Data);

public record DisableServiceRequest(string Reason);
public record DisableServiceResponse(bool Success, ServiceStatusData? Data);
public record ServiceStatusData(Guid Id, string ServiceName, string Status);

public record EnableServiceResponse(bool Success, ServiceStatusData? Data);

public record GetUnhealthyServicesResponse(bool Success, int Count, List<UnhealthyServiceData>? Data);
public record UnhealthyServiceData(
    Guid Id,
    string ServiceName,
    string Status,
    int ConsecutiveFailures,
    DateTime LastHealthCheckAt
);
```

## ServiceScaffoldException

The `ServiceScaffoldException` class serves as the base exception type for the service scaffold platform. It provides a consistent error handling mechanism with support for error codes, enabling structured error handling and reporting throughout the application. All service-specific exceptions in the platform inherit from this base class, allowing for centralized error handling and logging strategies.

### Usage Examples

```csharp
using System;
using DotnetServiceScaffold.Domain.Exceptions;

// Create a basic service scaffold exception
var exception = new ServiceScaffoldException("Service operation failed due to timeout");
Console.WriteLine(exception.Message); // "Service operation failed due to timeout"
Console.WriteLine(exception.ErrorCode); // null (no error code provided)

// Create an exception with an error code
var errorCodeException = new ServiceScaffoldException(
    "Database connection failed", 
    "DB_CONNECTION_FAILED"
);
Console.WriteLine(errorCodeException.ErrorCode); // "DB_CONNECTION_FAILED"

// Create an exception with inner exception
try
{
    // Some operation that might fail
    throw new InvalidOperationException("Invalid state");
}
catch (Exception ex)
{
    var wrappedException = new ServiceScaffoldException(
        "Service failed to process request", 
        "SERVICE_PROCESSING_ERROR",
        ex
    );
    Console.WriteLine(wrappedException.InnerException?.Message); // "Invalid state"
}

// Use with specific exception types
var notFoundException = new ServiceNotFoundException(Guid.NewGuid());
Console.WriteLine(notFoundException.Message); // "Service with ID [guid] not found"
Console.WriteLine(notFoundException.ErrorCode); // "SERVICE_NOT_FOUND"

var validationException = new ServiceValidationException("Invalid configuration value");
Console.WriteLine(validationException.Message); // "Invalid configuration value"
Console.WriteLine(validationException.ErrorCode); // "VALIDATION_ERROR"
Console.WriteLine(validationException.Errors.Count); // 1
```

## ServiceEvent

The `ServiceEvent` class records significant events that occur on a service, including restarts, status changes, errors, health check results, configuration updates, and deployment activities. It tracks event metadata such as severity levels, source hosts, stack traces, and acknowledgment status, enabling comprehensive monitoring, alerting, and incident response workflows for service reliability operations.

### Usage Examples

```csharp
using System;
using DotnetServiceScaffold.Domain.Models;
using DotnetServiceScaffold.Domain.Enums;

// Create a service event for a service restart
var restartEvent = new ServiceEvent
{
    Id = Guid.NewGuid(),
    ServiceId = Guid.Parse("550e8400-e29b-41d4-a716-446655440000"),
    EventType = ServiceEventType.ServiceRestarted,
    Message = "Service restarted after configuration update",
    Severity = "Information",
    SourceHost = "production-server-01",
    StackTrace = null,
    CreatedAt = DateTime.UtcNow
};

// Get event type description
string eventDescription = restartEvent.GetEventTypeDescription();
Console.WriteLine(eventDescription); // "Service Restarted"

// Check if event requires attention
bool isAlertWorthy = restartEvent.IsAlertWorthy();
Console.WriteLine(isAlertWorthy); // false (Information severity)

// Create a critical error event
var errorEvent = new ServiceEvent
{
    Id = Guid.NewGuid(),
    ServiceId = Guid.Parse("550e8400-e29b-41d4-a716-446655440000"),
    EventType = ServiceEventType.ErrorOccurred,
    Message = "Database connection timeout after 30 seconds",
    Severity = "Critical",
    SourceHost = "api-gateway-02",
    StackTrace = "at Npgsql.NpgsqlCommand.ExecuteReader()\n...",
    CreatedAt = DateTime.UtcNow
};

// Check if critical error requires immediate attention
bool requiresImmediateAttention = errorEvent.IsAlertWorthy();
Console.WriteLine(requiresImmediateAttention); // true (Critical severity)

// Acknowledge the critical error
Console.WriteLine(errorEvent.AcknowledgedAt); // False (not acknowledged yet)
errorEvent.Acknowledge();
Console.WriteLine(errorEvent.AcknowledgedAt); // True (acknowledged)
Console.WriteLine(errorEvent.AcknowledgedBy); // Timestamp of acknowledgment

// Create a health check failure event
var healthCheckFailedEvent = new ServiceEvent
{
    Id = Guid.NewGuid(),
    ServiceId = Guid.Parse("550e8400-e29b-41d4-a716-446655440000"),
    EventType = ServiceEventType.HealthCheckFailed,
    Message = "Health check endpoint returned 503 Service Unavailable",
    Severity = "Warning",
    SourceHost = "monitoring-probe-01",
    CreatedAt = DateTime.UtcNow
};

// Get health check event description
string healthCheckDescription = healthCheckFailedEvent.GetEventTypeDescription();
Console.WriteLine(healthCheckDescription); // "Health Check Failed"

// Access related service information (if loaded)
if (restartEvent.Service != null)
{
    Console.WriteLine($"Event belongs to service: {restartEvent.Service.ServiceName}");
}
```

## ResultTests

The `ResultTests` class provides comprehensive unit tests for the `Result` and `Result<T>` types, verifying all public members and edge cases. It tests success and failure scenarios, error handling, and value transformation through the `Map` method, ensuring the discriminated union pattern works correctly across different use cases.

### Usage Examples

```csharp
using DotnetServiceScaffold.Shared.Models;
using FluentAssertions;

// Test that Success() returns a result with IsSuccess set to true
var successResult = Result.Success();
successResult.IsSuccess.Should().BeTrue();

// Test that Failure() with message and code sets all error properties
var failureResult = Result.Failure("record not found", "ERR_404");
failureResult.IsSuccess.Should().BeFalse();
failureResult.ErrorMessage.Should().Be("record not found");
failureResult.ErrorCode.Should().Be("ERR_404");

// Test that Failure() from exception captures message and uses type name as code
var exception = new InvalidOperationException("invalid state transition");
var exceptionResult = Result.Failure(exception);
exceptionResult.IsSuccess.Should().BeFalse();
exceptionResult.ErrorMessage.Should().Be("invalid state transition");
exceptionResult.ErrorCode.Should().Be("InvalidOperationException");

// Test Map() on success result transforms value to new type
Result<int> source = Result<int>.Success(42);
var mappedResult = source.Map(v => $"value:{v}");
mappedResult.IsSuccess.Should().BeTrue();
mappedResult.Value.Should().Be("value:42");

// Test Map() on failure result propagates error without calling mapper
Result<string> failureSource = Result<string>.Failure("upstream failure", "ERR_SRC");
bool mapperInvoked = false;
var propagatedResult = failureSource.Map(v => {
    mapperInvoked = true;
    return v.ToUpper();
});
propagatedResult.IsSuccess.Should().BeFalse();
propagatedResult.ErrorMessage.Should().Be("upstream failure");
propagatedResult.ErrorCode.Should().Be("ERR_SRC");
mapperInvoked.Should().BeFalse(); // Mapper should not be invoked for failed results
```

## ResultTestsJsonExtensions

The `ResultTestsJsonExtensions` class provides convenient extension methods for serializing `Result` and `Result<T>` objects to JSON strings and deserializing them back to result types. It simplifies working with JSON in tests or other scenarios by offering both standard and try-based deserialization approaches, handling `JsonSerializerOptions` internally.

### Usage Example

```csharp
using DotnetServiceScaffold.Shared.Models;
using DotnetServiceScaffold.Tests;

// Serialize a successful Result to JSON
var success = Result.Success();
string json = success.ToJson();

// Deserialize from JSON back to Result
var result = ResultTestsJsonExtensions.FromJson(json);

// Try to deserialize to generic Result<int>
var genericJson = Result.Success(42).ToJson();
if (ResultTestsJsonExtensions.TryFromJson<int>(genericJson, out var genericResult))
{
    Console.WriteLine(genericResult?.Value); // Output: 42
}
```

## AuditServiceTests

The `AuditServiceTests` class provides comprehensive unit tests for the `AuditService` class, validating all public members and edge cases. These tests cover audit log creation with proper timestamps, retrieval of audit logs by user and entity, and verification that the audit service correctly interacts with the repository layer, ensuring comprehensive audit trail functionality.

### Usage Examples

```csharp
using System;
using System.Threading.Tasks;
using DotnetServiceScaffold.Application.Services;
using DotnetServiceScaffold.Domain.Models;
using DotnetServiceScaffold.Infrastructure.Data.Repository;
using NSubstitute;
using FluentAssertions;

// Initialize the audit service with a mock repository
var auditLogRepository = Substitute.For<IAuditLogRepository>();
var auditService = new AuditService(auditLogRepository);

// Create a test user ID and entity information
var userId = Guid.NewGuid();
var entityType = "User";
var entityId = Guid.NewGuid();
var action = "Create";
var details = "User account created";

// Test logging an audit entry
auditLogRepository.AddAuditLogAsync(Arg.Any<AuditLog>()).Returns(Task.CompletedTask);
auditLogRepository.GetAuditLogsByUserIdAsync(userId).Returns(new List<AuditLog> { new AuditLog
{
    UserId = userId,
    EntityType = entityType,
    EntityId = entityId,
    Action = action,
    Details = details,
    CreatedAt = DateTime.UtcNow
}});
auditLogRepository.GetAuditLogsByEntityAsync(entityType, entityId).Returns(new List<AuditLog> { new AuditLog
{
    UserId = userId,
    EntityType = entityType,
    EntityId = entityId,
    Action = action,
    Details = details,
    CreatedAt = DateTime.UtcNow
}});

// Log an audit entry
await auditService.LogAuditAsync(userId, entityType, entityId, action, details);

// Verify the audit log was added to the repository
auditLogRepository.Received(1).AddAuditLogAsync(Arg.Is<AuditLog>(log =>
    log.UserId == userId &&
    log.EntityType == entityType &&
    log.EntityId == entityId &&
    log.Action == action &&
    log.Details == details &&
    log.CreatedAt != default
));

// Retrieve audit logs for a user
var userLogs = await auditService.GetAuditLogsForUserAsync(userId);
userLogs.Should().ContainSingle(log => log.UserId == userId);

// Retrieve audit logs for an entity
var entityLogs = await auditService.GetAuditLogsForEntityAsync(entityType, entityId);
entityLogs.Should().ContainSingle(log => log.EntityId == entityId);

// Test empty result scenarios
var emptyUserLogs = await auditService.GetAuditLogsForUserAsync(Guid.NewGuid());
emptyUserLogs.Should().BeEmpty();

var emptyEntityLogs = await auditService.GetAuditLogsForEntityAsync("Service", Guid.NewGuid());
emptyEntityLogs.Should().BeEmpty();
```

## StringUtilityTests

The `StringUtilityTests` class provides comprehensive unit tests for the `StringUtility` class, verifying all public members and edge cases. It tests string truncation, case conversion, sensitive data masking, email validation, and null/empty input handling, ensuring the utility methods work correctly across different scenarios.

### Usage Examples

```csharp
using DotnetServiceScaffold.Shared.Utilities;
using FluentAssertions;

// Test Truncate method with long string
string longText = "This is a very long text that needs to be truncated for display purposes";
string truncated = StringUtility.Truncate(longText, 30);
truncated.Should().Be("This is a very long text...");
truncated.Length.Should().Be(30);

// Test Truncate with null or empty input
string? nullResult = StringUtility.Truncate(null, 10);
nullResult.Should().BeEmpty();

string emptyResult = StringUtility.Truncate(string.Empty, 10);
emptyResult.Should().BeEmpty();

// Test ToSnakeCase with camelCase input
string camelCase = "helloWorld";
string snakeCase = StringUtility.ToSnakeCase(camelCase);
snakeCase.Should().Be("hello_world");

// Test ToSnakeCase with PascalCase input
string pascalCase = "MyServiceName";
string snakeCase2 = StringUtility.ToSnakeCase(pascalCase);
snakeCase2.Should().Be("my_service_name");

// Test MaskSensitive with API key
string apiKey = "ABCDE12345FGHIJ";
string maskedKey = StringUtility.MaskSensitive(apiKey, visibleChars: 2);
maskedKey.Should().StartWith("AB");
maskedKey.Should().EndWith("IJ");
maskedKey.Should().Contain("*");
maskedKey.Length.Should().Be(apiKey.Length);

// Test IsValidEmail with valid email
bool isValidEmail = StringUtility.IsValidEmail("user@example.com");
isValidEmail.Should().BeTrue();

// Test IsValidEmail with invalid email
bool isInvalidEmail = StringUtility.IsValidEmail("not-an-email");
isInvalidEmail.Should().BeFalse();
```

## ResultExtensions

The `ResultExtensions` class provides utility methods for working with `Result` and `Result<T>` types, enabling operation chaining, result aggregation, and error handling. These extensions simplify common patterns like transforming successful results, combining multiple results, extracting values safely, and validating conditions.

### Usage Examples

```csharp
// Chain synchronous operations on successful results
var result = Result.Success()
    .Then<int>(_ => 42)
    .Then(value => value * 2);

// Chain asynchronous operations on successful results
var asyncResult = Result.Success()
    .ThenAsync(async _ => 
    {
        await Task.Delay(10);
        return "processed";
    });

// Convert non-generic Result to generic Result<T>
var genericResult = Result.Success().ToGeneric<string>();

// Combine multiple results into a single aggregated result
var combined = Result.Combine(
    Result.Success(),
    Result.Failure("Error 1"),
    Result.Failure("Error 2")
);

// Add validation to a successful result
var validated = Result.Success(25)
    .Also(value => 
    {
        if (value <= 0) 
            return Result.Failure("Value must be positive");
        return Result.Success();
    });

// Extract value or use a default on failure
var valueOrDefault = Result.Failure<int>("Invalid").GetValueOrDefault(0);

// Extract value or throw on failure
try 
{
    var value = Result.Success(42).GetValueOrThrow();
}
catch (Exception ex) 
{
    // Handle exception
}

// Get error details from a failed result
var (errorMessage, errorCode) = Result.Failure("Invalid", "ERR001").GetError();

// Create result based on a condition
var conditionResult = Result.FromCondition(
    42 > 20, 
    "Value must be greater than 20", 
    "VAL001"
);
```

These extensions provide a fluent API for handling success/failure scenarios while maintaining strong type safety and avoiding boilerplate error-checking code.

## ServiceMetric

The `ServiceMetric` class represents performance and health metrics for registered services, tracking CPU usage, memory consumption, disk usage, network activity, request patterns, and error rates. It provides calculated properties for derived metrics like error rates and severity ratings, along with formatting utilities for monitoring dashboards and alerting systems. Metrics are recorded at regular intervals to enable trend analysis, anomaly detection, and capacity planning across the service mesh.

### Usage Examples

```csharp
using System;
using DotnetServiceScaffold.Domain.Models;

// Create service metrics for a high-traffic API service
var metrics = new ServiceMetric
{
    Id = Guid.NewGuid(),
    ServiceId = Guid.Parse("550e8400-e29b-41d4-a716-446655440000"),
    CpuUsagePercent = 45.5m,
    MemoryUsagePercent = 68.2m,
    MemoryUsageBytes = 2147483648, // 2GB
    DiskUsagePercent = 32.7m,
    DiskUsageBytes = 5368709120, // 5GB
    ActiveConnections = 156,
    RequestsPerSecond = 245.8m,
    AverageResponseTimeMs = 85.3m,
    TotalRequests = 1254789,
    ErrorCount = 23,
    RecordedAt = DateTime.UtcNow,
    Notes = "Peak usage during daily sync job",
    Uptime = 0.995,
    HasAnomalies = false
};

// Calculate derived metrics
Console.WriteLine($"Error rate: {metrics.GetErrorRate():P2}"); // 0.0018%
Console.WriteLine($"Severity rating: {metrics.GetSeverityRating()}"); // "Medium"

// Format metrics for monitoring display
string formattedMetrics = metrics.FormatMetrics();
Console.WriteLine(formattedMetrics);

// Access related service information (if loaded)
if (metrics.Service != null)
{
    Console.WriteLine($"Service: {metrics.Service.ServiceName}");
}
```

## ServiceConfiguration

The `ServiceConfiguration` class stores configuration parameters for services and the platform. It provides strongly-typed methods for retrieving configuration values as integers, booleans, TimeSpans, and other common types, along with validation and masking utilities for sensitive data. Configuration entries can be scoped to specific services or be system-wide settings.

### Usage Examples

```csharp
using System;
using DotnetServiceScaffold.Domain.Models;

// Create a new service configuration for an API timeout setting
var timeoutConfig = new ServiceConfiguration
{
    Id = Guid.NewGuid(),
    Key = "API_TIMEOUT_SECONDS",
    Value = "30",
    ConfigType = "integer",
    Description = "Maximum time in seconds for API requests to complete",
    IsSystemConfig = true,
    CreatedAt = DateTime.UtcNow,
    UpdatedAt = DateTime.UtcNow
};

// Create a configuration for a feature flag
var featureFlag = new ServiceConfiguration
{
    Id = Guid.NewGuid(),
    Key = "FEATURE_NEW_DASHBOARD",
    Value = "true",
    ConfigType = "boolean",
    Description = "Enables the new dashboard interface",
    IsSystemConfig = false,
    CreatedAt = DateTime.UtcNow,
    UpdatedAt = DateTime.UtcNow
};

// Create a configuration for a maintenance window
var maintenanceWindow = new ServiceConfiguration
{
    Id = Guid.NewGuid(),
    Key = "MAINTENANCE_WINDOW",
    Value = "PT2H",  // ISO 8601 duration format: 2 hours
    ConfigType = "timespan",
    Description = "Duration of scheduled maintenance windows",
    IsSystemConfig = true,
    CreatedAt = DateTime.UtcNow,
    UpdatedAt = DateTime.UtcNow
};

// Create a sensitive configuration for an API key
var apiKeyConfig = new ServiceConfiguration
{
    Id = Guid.NewGuid(),
    Key = "EXTERNAL_API_KEY",
    Value = "sk_live_abc123xyz789",
    ConfigType = "string",
    Description = "API key for external payment service",
    IsEncrypted = true,
    IsSystemConfig = false,
    CreatedAt = DateTime.UtcNow,
    UpdatedAt = DateTime.UtcNow
};

// Retrieve configuration values with type safety
int timeoutSeconds = timeoutConfig.GetIntValue();
Console.WriteLine($"API timeout: {timeoutSeconds} seconds");

bool isFeatureEnabled = featureFlag.GetBoolValue();
Console.WriteLine($"Feature enabled: {isFeatureEnabled}");

TimeSpan maintenanceDuration = maintenanceWindow.GetTimeSpanValue();
Console.WriteLine($"Maintenance window: {maintenanceDuration.TotalHours} hours");

// Validate configuration values
bool isValid = timeoutConfig.ValidateValue();
Console.WriteLine($"Configuration is valid: {isValid}");

// Mask sensitive values for logging
string maskedApiKey = apiKeyConfig.GetMaskedValue();
Console.WriteLine($"API key: {maskedApiKey}");

// Update configuration values
apiKeyConfig.UpdateValue("sk_live_new_key_456def", Guid.Parse("550e8400-e29b-41d4-a716-446655440000"));
Console.WriteLine($"Updated API key at: {apiKeyConfig.UpdatedAt}");

// Create a configuration scoped to a specific service
var serviceScopedConfig = new ServiceConfiguration
{
    Id = Guid.NewGuid(),
    Key = "MAX_CONNECTIONS",
    Value = "100",
    ConfigType = "integer",
    ServiceId = Guid.Parse("123e4567-e89b-12d3-a456-426614174000"),
    Description = "Maximum concurrent connections for this service",
    IsSystemConfig = false,
    CreatedAt = DateTime.UtcNow,
    UpdatedAt = DateTime.UtcNow
};

// Access the related service
if (serviceScopedConfig.Service != null)
{
    Console.WriteLine($"Configuration belongs to service: {serviceScopedConfig.Service.ServiceName}");
}
```

This example demonstrates creating service configurations for different types of settings, retrieving typed values, validating configurations, masking sensitive data, and updating configuration values while maintaining audit trails.

## User

The `User` class represents an authenticated user in the system with comprehensive profile information, authentication state, and security tracking. It provides built-in methods for login tracking, account lockout management, and user validation, making it suitable for authentication services, user management APIs, and access control systems.

### Usage Examples

```csharp
using System;
using DotnetServiceScaffold.Domain.Models;

// Create a new user with required fields
var newUser = new User
{
    Id = Guid.NewGuid(),
    Email = "john.doe@example.com",
    FullName = "John Doe",
    PasswordHash = "$2a$12$hashed_password_here", // In production, use proper password hashing
    Role = "Administrator",
    IsActive = true,
    ProfileImageUrl = "https://example.com/images/john.jpg",
    Bio = "Senior software engineer with 10+ years of experience in .NET development",
    CreatedAt = DateTime.UtcNow,
    UpdatedAt = DateTime.UtcNow
};

// Validate user data before saving
bool isValid = newUser.IsValid();
Console.WriteLine($"User data valid: {isValid}");

// Record a successful login
newUser.RecordSuccessfulLogin();
Console.WriteLine($"Last login: {newUser.LastLoginAt}");
Console.WriteLine($"Login attempts reset: {newUser.LoginAttempts}");

// Simulate failed login attempts
for (int i = 0; i < 3; i++)
{
    newUser.RecordFailedLoginAttempt();
}
Console.WriteLine($"Failed attempts: {newUser.LoginAttempts}");
Console.WriteLine($"Account locked: {newUser.IsLocked}");

// Check if account is locked (auto-unlocks after 30 minutes)
bool isLocked = newUser.IsAccountLocked();
Console.WriteLine($"Is account locked: {isLocked}");

// Update user profile information
newUser.FullName = "Johnathan Doe";
newUser.Bio = "Senior software engineer specializing in distributed systems and cloud architecture";
newUser.ProfileImageUrl = "https://example.com/images/johnathan.jpg";
newUser.UpdateLastActivity();

// Check user status
Console.WriteLine($"User active: {newUser.IsActive}");
Console.WriteLine($"User role: {newUser.Role ?? "None"}");
Console.WriteLine($"Profile created: {newUser.CreatedAt:yyyy-MM-dd}");
Console.WriteLine($"Last updated: {newUser.UpdatedAt:yyyy-MM-dd HH:mm:ss}");

// Access navigation properties (empty collections by default)
Console.WriteLine($"API keys: {newUser.ApiKeys.Count}");
Console.WriteLine($"Managed services: {newUser.ManagedServices.Count}");
```

## UserService

The `UserService` class provides comprehensive user management functionality including user creation, authentication, password management, and user lifecycle operations. It handles user registration, login/logout tracking, password validation and changes, account unlocking, and API key authentication. The service integrates with repositories for data persistence and includes comprehensive logging for audit and debugging purposes.

## HttpClientFactoryValidation

The `HttpClientFactoryValidation` class provides validation helpers for `HttpClientFactory` instances and their configuration parameters. It ensures proper validation of HttpClient creation parameters including client names, API keys, bearer tokens, and base URLs, preventing runtime errors from invalid configurations.

### Usage Examples

```csharp
using System;
using System.Net.Http;
using DotnetServiceScaffold.Infrastructure.Integration;

// Validate an HttpClientFactory instance
var factory = new HttpClientFactory();
var validationErrors = HttpClientFactoryValidation.Validate(factory);
if (HttpClientFactoryValidation.IsValid(factory))
{
    Console.WriteLine("HttpClientFactory is valid");
}

// Ensure validation throws on invalid factory
try
{
    HttpClientFactoryValidation.EnsureValid(null); // Throws ArgumentNullException
}
catch (Exception ex)
{
    Console.WriteLine($"Validation caught error: {ex.Message}");
}

// Validate client name for CreateClient method
var clientName = "my-http-client";
var createClientErrors = HttpClientFactoryValidation.ValidateCreateClient(clientName);
if (HttpClientFactoryValidation.IsValidCreateClient(clientName))
{
    var httpClient = factory.CreateClient(clientName);
}

// Validate API key authentication parameters
var apiKey = "sk_live_abc123xyz789";
var authClientName = "authenticated-client";
var authErrors = HttpClientFactoryValidation.ValidateCreateAuthenticatedClient(apiKey, authClientName);
if (HttpClientFactoryValidation.IsValidCreateAuthenticatedClient(apiKey, authClientName))
{
    var authenticatedClient = factory.CreateAuthenticatedClient(apiKey, authClientName);
}

// Validate bearer token authentication parameters
var bearerToken = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9...";
var bearerClientName = "bearer-client";
var bearerErrors = HttpClientFactoryValidation.ValidateCreateBearerClient(bearerToken, bearerClientName);
if (HttpClientFactoryValidation.IsValidCreateBearerClient(bearerToken, bearerClientName))
{
    var bearerClient = factory.CreateBearerClient(bearerToken, bearerClientName);
}

// Validate base URL and client name parameters
var baseUrl = "https://api.example.com";
var baseClientName = "base-url-client";
var baseUrlErrors = HttpClientFactoryValidation.ValidateCreateClientWithBaseUrl(baseUrl, baseClientName);
if (HttpClientFactoryValidation.IsValidCreateClientWithBaseUrl(baseUrl, baseClientName))
{
    var baseUrlClient = factory.CreateClientWithBaseUrl(baseUrl, baseClientName);
}
```

### Usage Examples

```csharp
using System;
using System.Threading.Tasks;
using DotnetServiceScaffold.Application.Services;
using DotnetServiceScaffold.Domain.Models;

// Initialize the user service (typically via dependency injection)
var userService = new UserService(
    userRepository,
    apiKeyRepository,
    logger
);

// Create a new user account
var newUser = await userService.CreateUserAsync(
    email: "john.doe@example.com",
    fullName: "John Doe",
    password: "SecurePassword123!"
);
Console.WriteLine($"Created user: {newUser.Email} with ID: {newUser.Id}");

// Authenticate a user
var authenticatedUser = await userService.AuthenticateUserAsync(
    email: "john.doe@example.com",
    password: "SecurePassword123!"
);
if (authenticatedUser != null)
{
    Console.WriteLine($"User authenticated: {authenticatedUser.Email}");
}

// Get user by email
var retrievedUser = await userService.GetUserByEmailAsync("john.doe@example.com");
if (retrievedUser != null)
{
    Console.WriteLine($"Retrieved user: {retrievedUser.FullName}");
}

// Update user information
retrievedUser.FullName = "Johnathan Doe";
var updatedUser = await userService.UpdateUserAsync(retrievedUser);
Console.WriteLine($"Updated user: {updatedUser.FullName}");

// Change user password
bool passwordChanged = await userService.ChangePasswordAsync(
    userId: newUser.Id,
    oldPassword: "SecurePassword123!",
    newPassword: "NewSecurePassword456!"
);
Console.WriteLine($"Password changed successfully: {passwordChanged}");

// Validate password
bool isValidPassword = await userService.ValidatePasswordAsync(
    email: "john.doe@example.com",
    password: "NewSecurePassword456!"
);
Console.WriteLine($"Password validation: {isValidPassword}");

// Get active users
var activeUsers = await userService.GetActiveUsersAsync();
Console.WriteLine($"Active users count: {activeUsers.Count()}");

// Unlock a user account
await userService.UnlockUserAsync(newUser.Id);
Console.WriteLine("User account unlocked");

// Get user with API keys (for authentication scenarios)
var userWithKeys = await userService.GetUserWithApiKeysAsync(newUser.Id);
if (userWithKeys != null)
{
    Console.WriteLine($"User has {userWithKeys.ApiKeys.Count} API keys");
}

// Issue a scoped API key (the plaintext is returned once; only its SHA-256 secret hash is stored)
var issued = await apiKeyService.CreateAsync(newUser.Id, "reporting", new[] { ApiKeyScopes.Read });
Console.WriteLine($"Store this key now, it cannot be retrieved later: {issued.PlaintextKey}");

// Validate API key authentication
var validation = await apiKeyService.ValidateAsync(issued.PlaintextKey, sourceIp: "203.0.113.10");
if (validation.IsValid)
{
    Console.WriteLine($"API key authenticated user: {validation.User!.Email}");
}

// Delete a user account
await userService.DeleteUserAsync(newUser.Id);
Console.WriteLine("User account deleted");
```

## ApiKey

The `ApiKey` class represents API authentication keys for programmatic access to the scaffold system. It provides secure key management with validation, expiration tracking, IP restrictions, scope-based permissions, and usage analytics. API keys are associated with users and can be configured with customizable access controls including allowed IP addresses, permitted scopes, and expiration dates.

### Usage Examples

```csharp
using System;
using DotnetServiceScaffold.Domain.Models;

// Create a new API key for a user
var apiKey = new ApiKey
{
  Id = Guid.NewGuid(),
  UserId = Guid.Parse("550e8400-e29b-41d4-a716-446655440000"),
  Name = "Production API Key",
  KeyHash = "$2a$12$hashed_api_key_value_here", // Store only the hash
  KeyPrefix = "sk_live_", // First few characters for identification
  IsActive = true,
  Description = "API key for production service integration",
  AllowedScopes = "read:services,write:services,metrics:read",
  AllowedIps = "192.168.1.100,10.0.0.5,127.0.0.1",
  ExpiresAt = DateTime.UtcNow.AddDays(90),
  CreatedAt = DateTime.UtcNow
};

// Validate the API key configuration
bool isValid = apiKey.IsValid();
Console.WriteLine($"API key is valid: {isValid}");

// Check if the key has expired
bool isExpired = apiKey.IsExpired();
Console.WriteLine($"API key expired: {isExpired}");

// Get days until expiration
int? daysUntilExpiration = apiKey.GetDaysUntilExpiration();
if (daysUntilExpiration.HasValue)
{
  Console.WriteLine($"Days until expiration: {daysUntilExpiration} days");
}

// Check if the source IP is allowed
bool isIpAllowed = apiKey.IsIpAllowed("192.168.1.100");
Console.WriteLine($"IP 192.168.1.100 is allowed: {isIpAllowed}");

bool isIpBlocked = apiKey.IsIpAllowed("203.0.113.45");
Console.WriteLine($"IP 203.0.113.45 is allowed: {isIpBlocked}");

// Check if the requested scope is permitted
bool hasReadScope = apiKey.HasScope("read:services");
Console.WriteLine($"Has 'read:services' scope: {hasReadScope}");

bool hasWriteScope = apiKey.HasScope("write:metrics");
Console.WriteLine($"Has 'write:metrics' scope: {hasWriteScope}");

// Record API key usage
apiKey.RecordUsage();
Console.WriteLine($"Total API calls: {apiKey.ApiCallsCount}");
Console.WriteLine($"Last used at: {apiKey.LastUsedAt}");

// Revoke an API key (disable it)
apiKey.Revoke();
Console.WriteLine($"API key active after revocation: {apiKey.IsActive}");
```

## ServiceConfigurationExtensions

The `ServiceConfigurationExtensions` class provides helper methods for retrieving and updating service configuration values with type safety and validation. It includes methods for common data types like `double`, `decimal`, `DateTime`, and `Guid`, as well as utilities for checking system configuration flags and updating values conditionally.

### Usage Example

```csharp
var config = GetServiceConfiguration(); // Assume this retrieves a ServiceConfiguration instance

// Retrieve a string value with a default
var apiKey = config.GetValueOrDefault("API_KEY", "default123");

// Check if this is a system-level configuration
if (config.IsSystemConfiguration())
{
    // Safely retrieve an enum value
    var mode = config.GetEnumValue<EnvironmentMode>("ENV_MODE");
    
    // Update a numeric value only if it has changed
    config.UpdateValueIfChanged("MAX_RETRIES", 5);
}
else
{
    // Retrieve a Guid value
    var serviceId = config.GetGuidValue("SERVICE_ID");
    
    // Get a decimal value for a timeout setting
    var timeout = config.GetDecimalValue("REQUEST_TIMEOUT");
}
```

This example demonstrates retrieving configuration values of different types, checking system configuration status, and conditionally updating values while ensuring type safety.

## HealthCheckRepositoryIntegrationTestsExtensions

`HealthCheckRepositoryIntegrationTestsExtensions` supplies a set of helper methods that make integration testing of the health‑check repository straightforward. The methods allow you to create single or multiple `HealthCheckResult` entries, retrieve them, count results for a specific service, and assert that a result matches expected values, all with async support.

### Usage Example

```csharp
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

// Assume `repository` is an instance of the health‑check repository used in tests.
var repository = GetHealthCheckRepository(); // placeholder for test setup
var serviceId = Guid.NewGuid();

// Create and add a single health‑check result
var singleResult = await HealthCheckRepositoryIntegrationTestsExtensions
    .CreateAndAddHealthCheckResultAsync(repository, serviceId);

// Create several health‑check results at once
var multipleResults = await HealthCheckRepositoryIntegrationTestsExtensions
    .CreateMultipleHealthCheckResultsAsync(repository, serviceId, count: 3);

// Verify that the created result matches the expected service identifier
HealthCheckRepositoryIntegrationTestsExtensions.AssertHealthCheckResultMatches(singleResult, serviceId);

// Retrieve all health‑check results from the repository
List<HealthCheckResult> allResults = await HealthCheckRepositoryIntegrationTestsExtensions
    .GetAllHealthCheckResultsAsync(repository);

// Count how many results exist for a particular service
int resultCount = await HealthCheckRepositoryIntegrationTestsExtensions
    .CountHealthCheckResultsForServiceAsync(repository, serviceId);
```

These extension methods streamline the arrangement, execution, and verification phases of integration tests that involve health‑check data.

## DatabaseBenchmarks

The `DatabaseBenchmarks` class provides performance benchmarks for database operations. It measures the execution time of CRUD operations and query performance for common database interactions.

### Usage Example

```csharp
var benchmarks = new DatabaseBenchmarks();

await benchmarks.Setup();

// Run benchmarks
await benchmarks.CreateUser();
await benchmarks.ReadUserByEmail();
await benchmarks.UpdateUser();
await benchmarks.DeleteUser();
await benchmarks.CreateService();
await benchmarks.ListServices();
await benchmarks.BulkCreateUsers();
await benchmarks.TransactionCommit();

await benchmarks.Cleanup();
```

This example demonstrates how to use the `DatabaseBenchmarks` class to measure the performance of database operations.

## CacheBenchmarksExtensions

The `CacheBenchmarksExtensions` class provides extension methods for working with cached service data in benchmark scenarios. It offers convenience methods to retrieve healthy and unhealthy services, count services by health status, find services by ID or name, and calculate health percentages from the cached service list.

### Usage Example

```csharp
using System;
using System.Threading.Tasks;
using DotnetServiceScaffold.Benchmarks;

// Initialize the cache benchmarks
var benchmarks = new CacheBenchmarks();

// Get all healthy services from cache
var healthyServices = await benchmarks.GetHealthyServicesAsync();
Console.WriteLine($"Healthy services count: {healthyServices.Count}");

// Get all unhealthy services from cache
var unhealthyServices = await benchmarks.GetUnhealthyServicesAsync();
Console.WriteLine($"Unhealthy services count: {unhealthyServices.Count}");

// Get counts of healthy and unhealthy services
var healthyCount = await benchmarks.GetHealthyServiceCountAsync();
var unhealthyCount = await benchmarks.GetUnhealthyServiceCountAsync();
Console.WriteLine($"Service health summary - Healthy: {healthyCount}, Unhealthy: {unhealthyCount}");

// Find a specific service by ID
var serviceById = await benchmarks.GetServiceByIdAsync("svc-12345678");
if (serviceById != null)
{
    Console.WriteLine($"Found service by ID: {serviceById.Name} (Status: {serviceById.IsHealthy})");
}

// Find a specific service by name
var serviceByName = await benchmarks.GetServiceByNameAsync("user-api");
if (serviceByName != null)
{
    Console.WriteLine($"Found service by name: {serviceByName.Id} (Status: {serviceByName.IsHealthy})");
}

// Calculate health percentages
var healthyPercentage = await benchmarks.GetHealthyPercentageAsync();
var unhealthyPercentage = await benchmarks.GetUnhealthyPercentageAsync();
Console.WriteLine($"Health distribution - Healthy: {healthyPercentage}%, Unhealthy: {unhealthyPercentage}%");
```

This example demonstrates how to use the `CacheBenchmarksExtensions` methods to query and analyze cached service data efficiently.

## MetricsServiceExtensions

The `MetricsServiceExtensions` class provides extension methods for the `MetricsService` that add convenience overloads and additional metric recording capabilities. These extensions simplify common metric collection patterns including incrementing counters, recording gauges, measuring operation durations, and tracking asynchronous operations with automatic timing.

### Usage Example

```csharp
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using DotnetServiceScaffold.Infrastructure.Metrics;

// Initialize metrics service (typically via dependency injection)
var metricsService = new MetricsService();

// Increment a counter with a specific value
metricsService.IncrementCounter("http.requests.total", 42);

// Increment a counter with tags for dimensional metrics
var tags = new Dictionary<string, string>
{
    ["method"] = "GET",
    ["endpoint"] = "/api/users",
    ["status"] = "200"
};
metricsService.IncrementCounter("http.requests", 10, tags);

// Record a gauge metric (e.g., memory usage, active connections)
metricsService.RecordGauge("memory.usage_mb", 75.5);
metricsService.RecordGauge("active.connections", 156, tags);

// Record a timing metric in milliseconds
metricsService.RecordTiming("api.response_time_ms", 150);
metricsService.RecordTiming("database.query_time_ms", 85, tags);

// Measure async operation duration - generic version returns result
var userData = await metricsService.MeasureAsync("user_service.get_user", async () =>
{
    await Task.Delay(100);
    return new { Id = 123, Name = "John Doe" };
});

// Measure async operation duration - non-generic version for void operations
await metricsService.MeasureAsync("cleanup.task", async () =>
{
    await Task.Delay(50);
});

// Convenience method to increment counter by 1
metricsService.Increment("requests.processed");
metricsService.Increment("requests.processed", tags);

// Record gauge with value 0 (useful for tracking resource presence)
metricsService.RecordGaugeZero("resource.available");
metricsService.RecordGaugeZero("cache.hit", tags);

// Measure synchronous action duration
metricsService.RecordActionTime("cache.lookup", () =>
{
    // Simulate cache lookup
    System.Threading.Thread.Sleep(25);
});
```

## ServiceDiscoveryOptionsValidation

The `ServiceDiscoveryOptionsValidation` class provides validation helpers for service discovery configuration options. It validates `ServiceDiscoveryOptions`, `DnsDiscoveryOptions`, `RegistryDiscoveryOptions`, and `SelfRegistrationOptions` instances, returning detailed error messages for invalid configurations or throwing exceptions when validation fails. This ensures service discovery settings are properly configured before use.

### Usage Example

```csharp
using System;
using DotnetServiceScaffold.Infrastructure.ServiceDiscovery;

// Create valid service discovery options
var options = new ServiceDiscoveryOptions
{
    CacheTtl = TimeSpan.FromSeconds(30),
    RefreshInterval = TimeSpan.FromSeconds(15),
    ResolutionTimeout = TimeSpan.FromSeconds(5),
    Dns = new DnsDiscoveryOptions
    {
        SearchDomain = "example.com",
        DnsServerAddress = "8.8.8.8",
        DnsServerPort = 53,
        DefaultPort = 8080,
        DefaultScheme = "https",
        MaxRetries = 3,
        SocketTimeout = TimeSpan.FromSeconds(2)
    },
    Registry = new RegistryDiscoveryOptions
    {
        AgentEndpoint = "https://registry.example.com:8500",
        HeartbeatInterval = TimeSpan.FromSeconds(10)
    },
    SelfRegistration = new SelfRegistrationOptions
    {
        Enabled = true,
        ServiceName = "my-service",
        AdvertisePort = 8080,
        AdvertiseScheme = "https",
        HealthCheckPath = "/health"
    }
};

// Validate and check if options are valid
var validationErrors = options.Validate();
if (options.IsValid())
{
    Console.WriteLine("Service discovery options are valid!");
}
else
{
    Console.WriteLine("Validation errors:");
    foreach (var error in validationErrors)
    {
        Console.WriteLine($"- {error}");
    }
}

// Validate nested options individually
var dnsValid = options.Dns.IsValid();
var registryValid = options.Registry.IsValid();
var selfRegistrationValid = options.SelfRegistration.IsValid();

// Use EnsureValid to throw exception on invalid configuration
try
{
    options.EnsureValid();
    options.Dns.EnsureValid();
    options.Registry.EnsureValid();
    options.SelfRegistration.EnsureValid();
    Console.WriteLine("All options are valid and ready for use!");
}
catch (ArgumentException ex)
{
    Console.WriteLine($"Configuration error: {ex.Message}");
}
```

## ServiceDiscoveryServiceExtensions

The `ServiceDiscoveryServiceExtensions` class provides extension methods for the `ServiceDiscoveryService` that simplify service discovery operations. These extensions offer convenient ways to discover healthy endpoints, check service health, retrieve service statistics in batches, filter registered services, and discover services using wildcard patterns.

### Usage Example

```csharp
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using DotnetServiceScaffold.Infrastructure.ServiceDiscovery;
using DotnetServiceScaffold.Domain.Models;

// Initialize service discovery (typically via dependency injection)
var serviceDiscovery = new ServiceDiscoveryService(...);

// Discover a healthy endpoint for a specific service (throws if none available)
var userServiceEndpoint = await serviceDiscovery.DiscoverHealthyEndpointOrThrowAsync("user-api");
Console.WriteLine($"Discovered endpoint: {userServiceEndpoint.Endpoint}");

// Check if a service is healthy
bool isHealthy = await serviceDiscovery.IsServiceHealthyAsync("payment-service");
Console.WriteLine($"Payment service healthy: {isHealthy}");

// Get statistics for multiple services in a single batch operation
var serviceNames = new[] { "user-api", "payment-service", "notification-service" };
var stats = await serviceDiscovery.GetServiceStatsBatchAsync(serviceNames);

foreach (var kvp in stats)
{
    Console.WriteLine($"{kvp.Key}: Success Rate = {kvp.Value.SuccessRate:P0}, " +
                     $"Response Time = {kvp.Value.AverageResponseTimeMs}ms");
}

// Get count of registered services
int totalServices = await serviceDiscovery.GetRegisteredServicesCountAsync();
Console.WriteLine($"Total registered services: {totalServices}");

// Discover services matching a pattern (supports wildcards * and ?)
var matchingServices = await serviceDiscovery.DiscoverByPatternAsync("*-api");
Console.WriteLine($"Found {matchingServices.Count} services matching pattern '*-api'");

// Get filtered list of registered services
var enabledServices = await serviceDiscovery.GetRegisteredServicesAsync(
    name => name.StartsWith("user", StringComparison.OrdinalIgnoreCase)
);
Console.WriteLine($"Found {enabledServices.Count} user services");

// Get statistics for a single service
var userServiceStats = await serviceDiscovery.GetServiceStatsAsync("user-api");
if (userServiceStats.IsSuccess && userServiceStats.Value is not null)
{
    Console.WriteLine($"User API - Success Rate: {userServiceStats.Value.SuccessRate:P0}, " +
                     $"Active Instances: {userServiceStats.Value.ActiveInstances}");
}
```

## MetricsBenchmarks

The `MetricsBenchmarks` class provides performance benchmarks for in-process metric collection. It measures the overhead of incrementing counters, recording timings, and retrieving metrics.

### Usage Example

```csharp
var metrics = new MetricsService(NullLogger<MetricsService>.Instance);

// Pre-populate some counters
for (int i = 0; i < 50; i++)
{
    metrics.IncrementCounter("requests.total");
    metrics.RecordTiming("request.duration_ms", 10 + i % 200);
    metrics.RecordGauge("memory.mb", 128 + i * 0.5);
}

metrics.IncrementCounterNoTags();
metrics.IncrementCounterOneTag();
metrics.IncrementCounterThreeTags();
metrics.RecordTimingNoTags();
metrics.RecordTimingThreeTags();
metrics.RecordGauge();
var metricsSnapshot = metrics.GetMetricsAsync().Result;
```

This example demonstrates how to use the `MetricsBenchmarks` class to measure the performance of metric collection.

## AuditLogRepositoryValidation

The `AuditLogRepositoryValidation` class provides validation helpers for `AuditLogRepository` instances and method parameters. It validates repository state before operations and ensures method parameters like user IDs, entity types, and count values are within acceptable ranges. This validation layer helps maintain data integrity and prevents invalid operations on audit logs.

### Usage Examples

```csharp
using System;
using DotnetServiceScaffold.Infrastructure.Data.Repository;

// Validate an AuditLogRepository instance before use
var repository = new AuditLogRepository(...);
var validationErrors = AuditLogRepositoryValidation.Validate(repository);
if (AuditLogRepositoryValidation.IsValid(repository))
{
    Console.WriteLine("AuditLogRepository is valid and ready for use");
}

// Validate repository parameters using EnsureValid (throws on invalid)
try
{
    AuditLogRepositoryValidation.EnsureValid(repository);
    Console.WriteLine("Repository validation passed");
}
catch (ArgumentException ex)
{
    Console.WriteLine($"Repository validation failed: {ex.Message}");
}

// Validate GetByUserIdAsync parameters
var userId = Guid.NewGuid();
var userLogsErrors = AuditLogRepositoryValidation.ValidateGetByUserIdParameters(userId, count: 100);
if (AuditLogRepositoryValidation.IsGetByUserIdParametersValid(userId, count: 100))
{
    var userLogs = await repository.GetByUserIdAsync(userId, 100);
}

// Validate GetByEntityAsync parameters
var entityType = "User";
var entityId = Guid.NewGuid();
var entityLogsErrors = AuditLogRepositoryValidation.ValidateGetByEntityParameters(entityType, entityId);
if (AuditLogRepositoryValidation.IsGetByEntityParametersValid(entityType, entityId))
{
    var entityLogs = await repository.GetByEntityAsync(entityType, entityId);
}

// Validate GetRecentLogsAsync parameters
var recentLogsErrors = AuditLogRepositoryValidation.ValidateGetRecentLogsParameters(count: 200);
if (AuditLogRepositoryValidation.IsGetRecentLogsParametersValid(count: 200))
{
    var recentLogs = await repository.GetRecentLogsAsync(200);
}

// Validate GetFailedActionsAsync parameters
var failedActionsErrors = AuditLogRepositoryValidation.ValidateGetFailedActionsParameters(count: 50);
if (AuditLogRepositoryValidation.IsGetFailedActionsParametersValid(count: 50))
{
    var failedActions = await repository.GetFailedActionsAsync(50);
}

// Validate DeleteOldLogsAsync parameters
var deleteParamsErrors = AuditLogRepositoryValidation.ValidateDeleteOldLogsParameters(daysToKeep: 30);
if (AuditLogRepositoryValidation.IsDeleteOldLogsParametersValid(daysToKeep: 30))
{
    await repository.DeleteOldLogsAsync(30);
}
```

## HttpUtilityValidation

The `HttpUtilityValidation` class provides comprehensive validation helpers for HTTP-related components such as authentication credentials, status codes, URLs, headers, and query parameters. It ensures that HTTP request inputs conform to expected standards and constraints, enabling robust error checking before executing network operations.

### Usage Example

```csharp
using System;
using System.Collections.Generic;
using DotnetServiceScaffold.Shared.Utilities;

// Validate Basic authentication credentials
string username = "admin";
string password = "password123";
if (HttpUtilityValidation.IsValidBasicAuth(username, password))
{
    Console.WriteLine("Credentials are valid.");
}

// Validate a bearer token and status code
string token = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9...";
int statusCode = 200;

if (HttpUtilityValidation.IsValidBearerToken(token) && HttpUtilityValidation.IsValidStatusCode(statusCode))
{
    Console.WriteLine("Token and status code are valid.");
}

// Validate a base URL and path
string baseUrl = "https://api.example.com";
string path = "/v1/users";

if (HttpUtilityValidation.IsValidBaseUrl(baseUrl) && HttpUtilityValidation.IsValidPath(path))
{
    Console.WriteLine("URL and path are valid.");
}

// Validate query parameters
var queryParams = new Dictionary<string, string> { { "limit", "10" }, { "offset", "0" } };
if (HttpUtilityValidation.IsValidQueryParameters(queryParams))
{
    Console.WriteLine("Query parameters are valid.");
}

// Validate retry attempt
int retryAttempt = 3;
if (HttpUtilityValidation.IsValidRetryAttempt(retryAttempt))
{
    Console.WriteLine("Retry attempt is within valid range.");
}

// Use Ensure methods to throw exceptions on validation failure
try
{
    HttpUtilityValidation.EnsureValidBaseUrl("invalid-url");
}
catch (ArgumentException ex)
{
    Console.WriteLine($"Validation failed: {ex.Message}");
}
```

## MetricsServiceValidation

The `MetricsServiceValidation` class provides validation helpers for `MetricsService` instances and metric data. It ensures metric names follow naming conventions, validates metric values are within acceptable ranges, and provides comprehensive validation methods for counters, gauges, timings, and tags. This validation layer helps maintain data integrity and prevents invalid metrics from being recorded.

### Usage Example

```csharp
using System;
using System.Collections.Generic;
using DotnetServiceScaffold.Infrastructure.Metrics;

// Initialize metrics service
var metricsService = new MetricsService();

// Validate the metrics service instance
var validationErrors = MetricsServiceValidation.Validate(metricsService);
if (MetricsServiceValidation.IsValid(metricsService))
{
Console.WriteLine("Metrics service is valid");
}

// Validate metric names before recording
string metricName = "http_requests_total";
var nameErrors = MetricsServiceValidation.ValidateMetricName(metricName);
if (nameErrors.Count == 0)
{
Console.WriteLine($"Metric name '{metricName}' is valid");
}

// Validate counter values
long requestCount = 42;
var counterErrors = MetricsServiceValidation.ValidateCounterValue(requestCount);
if (counterErrors.Count == 0)
{
metricsService.IncrementCounter(metricName);
}

// Validate gauge values (e.g., memory usage)
double memoryUsage = 75.5;
var gaugeErrors = MetricsServiceValidation.ValidateGaugeValue(memoryUsage);
if (gaugeErrors.Count == 0)
{
metricsService.RecordGauge("memory.usage_mb", memoryUsage);
}

// Validate timing values (e.g., request durations)
long responseTime = 150;
var timingErrors = MetricsServiceValidation.ValidateTimingValue(responseTime);
if (timingErrors.Count == 0)
{
metricsService.RecordTiming("api.response_time_ms", responseTime);
}

// Validate metric tags
var tags = new Dictionary<string, string>
{
["method"] = "GET",
["status"] = "200",
["endpoint"] = "/api/users"
};
var tagErrors = MetricsServiceValidation.ValidateTags(tags);
if (tagErrors.Count == 0)
{
metricsService.IncrementCounter("http.requests", tags);
}

// Throw exception on invalid service (alternative to checking IsValid)
try
{
MetricsServiceValidation.EnsureValid(metricsService);
Console.WriteLine("Metrics service is valid and ready for use");
}
catch (ArgumentException ex)
{
Console.WriteLine($"Validation failed: {ex.Message}");
}
```

## PrometheusFormatterTests

The `PrometheusFormatterTests` class provides comprehensive unit tests for the `PrometheusFormatter` class, which converts application metrics into Prometheus exposition format. It verifies correct formatting of counter, gauge, and timer metrics, handles edge cases like null inputs and empty collections, validates metric name sanitization, and ensures proper handling of tagged metrics with labels.

### Usage Examples

```csharp
using System;
using System.Collections.Generic;
using DotnetServiceScaffold.Infrastructure.Metrics;

// Initialize the Prometheus formatter
var formatter = new PrometheusFormatter();

// Format counter metrics
var counterMetrics = new Dictionary<string, object>
{
    ["http.requests"] = new { type = "counter", value = 42.0 }
};
string counterOutput = formatter.Format(counterMetrics, "app");
Console.WriteLine(counterOutput);
// Output contains: # TYPE app_http_requests counter
//                app_http_requests_total 42

// Format gauge metrics
var gaugeMetrics = new Dictionary<string, object>
{
    ["memory.used"] = new { type = "gauge", value = 128.5 }
};
string gaugeOutput = formatter.Format(gaugeMetrics, "app");
Console.WriteLine(gaugeOutput);
// Output contains: # TYPE app_memory_used gauge
//                app_memory_used 128.5

// Format timer metrics with multiple series
var timerMetrics = new Dictionary<string, object>
{
    ["db.query"] = new { type = "timer", totalMs = 500.0, count = 10L, avgMs = 50.0, minMs = 5L, maxMs = 150L }
};
string timerOutput = formatter.Format(timerMetrics, "app");
Console.WriteLine(timerOutput);
// Output contains: app_db_query_sum 500
//                app_db_query_count 10
//                app_db_query_min_ms 5
//                app_db_query_max_ms 150

// Handle tagged metrics with labels
var taggedMetrics = new Dictionary<string, object>
{
    ["http.requests[method=GET,status=200]"] = new { type = "counter", value = 10.0 }
};
string taggedOutput = formatter.Format(taggedMetrics, "svc");
Console.WriteLine(taggedOutput);
// Output contains: svc_http_requests_total{method="GET",status="200"} 10

// Empty metrics collection returns empty string
var emptyMetrics = new Dictionary<string, object>();
string emptyOutput = formatter.Format(emptyMetrics, "app");
Console.WriteLine(emptyOutput); // ""
```

## PerformanceUtility

The `PerformanceUtility` class provides performance monitoring and measurement utilities for tracking execution time, memory usage, CPU utilization, and garbage collection statistics. It includes methods for measuring synchronous and asynchronous operations, retrieving system resource usage, and formatting performance data for logging and monitoring purposes.

## StringUtility

The `StringUtility` class provides utility methods for common string operations including truncation, URL slug generation, case conversion, sensitive data masking, validation, and text manipulation. These methods are optimized for performance with minimal allocations and include support for null safety throughout.

### Usage Examples

```csharp
using System;
using DotnetServiceScaffold.Shared.Utilities;

// Truncate long text for display (keeps last 4 characters visible)
string longText = "This is a very long text that needs to be truncated for display purposes";
string truncated = StringUtility.Truncate(longText, 30);
Console.WriteLine(truncated); // "This is a very long text..."

// Convert text to URL-friendly slug
string title = "My Awesome Blog Post Title!";
string slug = StringUtility.ToSlug(title);
Console.WriteLine(slug); // "my-awesome-blog-post-title"

// Convert PascalCase to snake_case
string pascalCase = "UserAccountServiceManager";
string snakeCase = StringUtility.ToSnakeCase(pascalCase);
Console.WriteLine(snakeCase); // "user_account_service_manager"

// Convert snake_case to camelCase
string snakeCaseText = "user_account_service_manager";
string camelCase = StringUtility.ToCamelCase(snakeCaseText);
Console.WriteLine(camelCase); // "userAccountServiceManager"

// Mask sensitive information (keeps first and last 4 characters visible)
string apiKey = "sk_live_1234567890abcdef";
string maskedKey = StringUtility.MaskSensitive(apiKey);
Console.WriteLine(maskedKey); // "sk_l***ef"

// Generate a random string for tokens or session IDs
string randomToken = StringUtility.GenerateRandomString(32);
Console.WriteLine(randomToken); // "XyZ9aBcD3eFgH4iJ5kL6mN7oP8qR"

// Validate email format
bool isValidEmail = StringUtility.IsValidEmail("user@example.com");
Console.WriteLine(isValidEmail); // true

bool isInvalidEmail = StringUtility.IsValidEmail("invalid-email");
Console.WriteLine(isInvalidEmail); // false

// Strip HTML tags from user-provided content
string htmlContent = "<p>Hello <strong>World</strong>!</p>";
string plainText = StringUtility.StripHtmlTags(htmlContent);
Console.WriteLine(plainText); // "Hello World!"

// Repeat a string multiple times
string repeated = StringUtility.Repeat("ha", 3);
Console.WriteLine(repeated); // "hahaha"
```

## ValidationUtility

The `ValidationUtility` class provides utility methods for validating input data including strings, collections, and common formats like URLs, email addresses, phone numbers, passwords, GUIDs, IP addresses, and JSON. The validation methods throw `ArgumentException` or `ArgumentNullException` on validation failures, making them suitable for parameter validation in public APIs and service methods.

### Usage Examples

```csharp
using System;
using System.Collections.Generic;
using DotnetServiceScaffold.Shared.Utilities;

// Validate that a string is not null or empty
ValidationUtility.ValidateNotNullOrEmpty("username", nameof(username));

// Validate that a value is within a specified range
ValidationUtility.ValidateRange(42, 0, 100, nameof(age));

// Validate that a string length is within specified bounds
ValidationUtility.ValidateLength("password123", 8, 64, nameof(password));

// Validate a password meets minimum security requirements
bool isStrongPassword = ValidationUtility.IsPasswordStrong("SecureP@ssw0rd");
Console.WriteLine(isStrongPassword); // true

bool isWeakPassword = ValidationUtility.IsPasswordStrong("weak");
Console.WriteLine(isWeakPassword); // false

// Validate a URL is properly formatted
bool isValidUrl = ValidationUtility.IsValidUrl("https://example.com/api/users");
Console.WriteLine(isValidUrl); // true

bool isInvalidUrl = ValidationUtility.IsValidUrl("not-a-url");
Console.WriteLine(isInvalidUrl); // false

// Validate a phone number
bool isValidPhone = ValidationUtility.IsValidPhoneNumber("+1-555-123-4567");
Console.WriteLine(isValidPhone); // true

// Validate an email address
bool isValidEmail = ValidationUtility.IsValidEmail("user@example.com");
Console.WriteLine(isValidEmail); // true

bool isInvalidEmail = ValidationUtility.IsValidEmail("invalid-email");
Console.WriteLine(isInvalidEmail); // false

// Validate a UUID/GUID string
bool isValidGuid = ValidationUtility.IsValidGuid("550e8400-e29b-41d4-a716-446655440000");
Console.WriteLine(isValidGuid); // true

// Validate an IP address (IPv4 or IPv6)
bool isValidIp = ValidationUtility.IsValidIpAddress("192.168.1.1");
Console.WriteLine(isValidIp); // true

bool isValidIpv6 = ValidationUtility.IsValidIpAddress("2001:0db8:85a3:0000:0000:8a2e:0370:7334");
Console.WriteLine(isValidIpv6); // true

// Validate a JSON string can be parsed
bool isValidJson = ValidationUtility.IsValidJson("{\"name\":\"John\",\"age\":30}");
Console.WriteLine(isValidJson); // true

// Validate a collection is not null or empty
ValidationUtility.ValidateCollectionNotEmpty(new List<string> { "item1", "item2" }, nameof(items));

// Validate that a value matches a regex pattern
bool matchesPattern = ValidationUtility.MatchesPattern("ABC-123", "^[A-Z]{3}-\\d{3}$");
Console.WriteLine(matchesPattern); // true
```

## CollectionUtility

The `CollectionUtility` class provides utility methods for common collection operations including batching, chunking, grouping, filtering, and manipulation. These methods help simplify working with collections by providing functional-style operations that maintain immutability and support LINQ-style chaining.

## CollectionUtilityTests

The `CollectionUtilityTests` class provides comprehensive unit tests for the `CollectionUtility` class, ensuring that collection manipulation methods like null/empty checks, element retrieval with defaults, and pagination function correctly. These tests cover various scenarios, including edge cases and out-of-range inputs, to maintain the reliability of the utility methods.

### Usage Examples

```csharp
using DotnetServiceScaffold.Shared.Utilities;
using FluentAssertions;
using Xunit;

// Arrange: Set up a collection and parameters for testing
var items = Enumerable.Range(1, 100).ToList();
var list = new List<int> { 1, 2, 3 };

// Test IsNullOrEmpty checks
CollectionUtility.IsNullOrEmpty(null as IEnumerable<string>).Should().BeTrue();
CollectionUtility.IsNullOrEmpty(new List<string>()).Should().BeTrue();
CollectionUtility.IsNullOrEmpty(new List<string> { "item" }).Should().BeFalse();

// Test GetOrDefault functionality
CollectionUtility.GetOrDefault(list, 1).Should().Be(2); // Valid index
CollectionUtility.GetOrDefault(list, -1).Should().Be(default(int)); // Negative index
CollectionUtility.GetOrDefault(list, 5).Should().Be(default(int)); // Out of range

// Test Paginate functionality
var pageNumber = 3;
var pageSize = 10;
var paginated = CollectionUtility.Paginate(items, pageNumber, pageSize);
paginated.Should().HaveCount(pageSize);
paginated.First().Should().Be(21);

// Test Paginate edge case
var emptyPage = CollectionUtility.Paginate(items, 999, pageSize);
emptyPage.Should().BeEmpty();
```

## CacheAndCollectionTests

The `CacheAndCollectionTests` class provides comprehensive unit tests for cache and collection utilities, verifying all public members and edge cases. It tests password strength validation, range validation, batching operations, partitioning, and in-memory cache functionality, ensuring the utility methods work correctly across different scenarios.

## ConfigurationServiceTests

The `ConfigurationServiceTests` class provides comprehensive unit tests for the `ConfigurationService` class, validating all public members and edge cases. These tests cover configuration retrieval by ID and key, creation with duplicate key validation, and update operations with existence checking, ensuring the configuration service handles all scenarios correctly.

### Usage Examples

```csharp
using System;
using System.Threading.Tasks;
using DotnetServiceScaffold.Application.Services;
using DotnetServiceScaffold.Domain.Models;
using DotnetServiceScaffold.Infrastructure.Data.Repository;
using NSubstitute;
using FluentAssertions;

// Initialize the configuration service with a mock repository
var configurationRepository = Substitute.For<IConfigurationRepository>();
var configurationService = new ConfigurationService(configurationRepository);

// Create a test configuration
var testConfig = new ServiceConfiguration
{
    Id = Guid.NewGuid(),
    Key = "TestFeatureFlag",
    Value = "true",
    ConfigType = "boolean",
    Description = "Feature flag for new dashboard interface",
    IsSystemConfig = false,
    CreatedAt = DateTime.UtcNow,
    UpdatedAt = DateTime.UtcNow
};

// Test creating a new configuration
configurationRepository.GetConfigurationByKeyAsync(testConfig.Key).Returns((ServiceConfiguration)null);
configurationRepository.AddConfigurationAsync(Arg.Any<ServiceConfiguration>()).Returns(Task.CompletedTask);

var createdConfig = await configurationService.CreateConfigurationAsync(testConfig);
createdConfig.Should().NotBeNull();
createdConfig.Key.Should().Be(testConfig.Key);

// Test retrieving configuration by ID
configurationRepository.GetConfigurationByIdAsync(testConfig.Id).Returns(testConfig);
var retrievedById = await configurationService.GetConfigurationByIdAsync(testConfig.Id);
retrievedById.Should().Be(testConfig);

// Test retrieving configuration by key
configurationRepository.GetConfigurationByKeyAsync(testConfig.Key).Returns(testConfig);
var retrievedByKey = await configurationService.GetConfigurationByKeyAsync(testConfig.Key);
retrievedByKey.Should().Be(testConfig);

// Test updating an existing configuration
var updatedConfig = new ServiceConfiguration
{
    Id = testConfig.Id,
    Key = "TestFeatureFlag",
    Value = "false", // Flip the flag
    ConfigType = "boolean",
    Description = "Feature flag for new dashboard interface",
    IsSystemConfig = false,
    CreatedAt = testConfig.CreatedAt,
    UpdatedAt = DateTime.UtcNow
};

configurationRepository.GetConfigurationByIdAsync(testConfig.Id).Returns(testConfig);
configurationRepository.UpdateConfigurationAsync(Arg.Any<ServiceConfiguration>()).Returns(Task.CompletedTask);
configurationRepository.GetConfigurationByKeyAsync(updatedConfig.Key).Returns((ServiceConfiguration)null);

await configurationService.UpdateConfigurationAsync(updatedConfig);

// Test error scenarios - attempting to create duplicate key
var duplicateConfig = new ServiceConfiguration
{
    Key = "TestFeatureFlag",
    Value = "true"
};

configurationRepository.GetConfigurationByKeyAsync(duplicateConfig.Key).Returns(testConfig);

Func<Task> createDuplicateAction = async () => await configurationService.CreateConfigurationAsync(duplicateConfig);
await createDuplicateAction.Should().ThrowAsync<ServiceScaffoldException>();

// Test error scenarios - attempting to update non-existent configuration
var nonExistentConfig = new ServiceConfiguration
{
    Id = Guid.NewGuid(),
    Key = "NonExistent",
    Value = "value"
};

configurationRepository.GetConfigurationByIdAsync(nonExistentConfig.Id).Returns((ServiceConfiguration)null);

Func<Task> updateNonExistentAction = async () => await configurationService.UpdateConfigurationAsync(nonExistentConfig);
await updateNonExistentAction.Should().ThrowAsync<ServiceScaffoldException>();
```

### Usage Examples

```csharp
using DotnetServiceScaffold.Tests;
using FluentAssertions;

// Test password strength validation with various inputs
bool isStrongPassword = CacheAndCollectionTests.IsPasswordStrong_VariousPasswords_ReturnsExpectedStrengthAssessment(
    "SecureP@ssw0rd123", 
    true
);
Console.WriteLine($"Strong password test passed: {isStrongPassword}");

// Test range validation that throws ArgumentException
try
{
    CacheAndCollectionTests.ValidateRange_ValueAboveUpperBound_ThrowsArgumentExceptionWithParamName();
    Console.WriteLine("Range validation test passed");
}
catch (Exception ex)
{
    Console.WriteLine($"Range validation correctly threw: {ex.GetType().Name}");
}

// Test batching operations on collections
var tenElements = Enumerable.Range(1, 10);
var batches = tenElements.Batch(3).ToList();
Console.WriteLine($"Batching 10 elements with size 3 produces {batches.Count} batches");
// Output: Batching 10 elements with size 3 produces 4 batches

// Test partitioning operations to separate collections based on predicates
var numbers = new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 };
var (evens, odds) = numbers.Partition(n => n % 2 == 0);
Console.WriteLine($"Partitioning produces {evens.Count()} even numbers and {odds.Count()} odd numbers");
// Output: Partitioning produces 5 even numbers and 5 odd numbers

// Test in-memory cache operations
var cache = new InMemoryCacheService();
await cache.SetAsync("test-key", "test-value", TimeSpan.FromMinutes(5));
var cachedValue = await cache.GetAsync<string>("test-key");
Console.WriteLine($"Cache get/set operations work correctly: {cachedValue == "test-value"}");

// Test cache removal operations
await cache.SetAsync("temp-key", "temporary-value");
await cache.RemoveAsync("temp-key");
bool exists = await cache.ExistsAsync("temp-key");
Console.WriteLine($"Cache removal works correctly: {exists == false}");
```

### Usage Examples

```csharp
using System;
using System.Collections.Generic;
using DotnetServiceScaffold.Shared.Utilities;

// Batch a large collection into smaller chunks for processing
var numbers = Enumerable.Range(1, 100);
var batches = numbers.Batch(10);
foreach (var batch in batches)
{
    Console.WriteLine(string.Join(", ", batch));
}

// Chunk a collection into groups of specified size
var fruits = new List<string> { "apple", "banana", "orange", "grape", "kiwi", "melon" };
var chunks = fruits.Chunk(2);
foreach (var chunk in chunks)
{
    Console.WriteLine($"Chunk: {string.Join(", ", chunk)}");
}

// Check if two collections contain the same elements (order-independent)
var list1 = new List<int> { 1, 2, 3, 4, 5 };
var list2 = new List<int> { 5, 4, 3, 2, 1 };
bool sameElements = list1.ContainsSameElements(list2);
Console.WriteLine(sameElements); // true

// Get common elements between two collections
var setA = new HashSet<int> { 1, 2, 3, 4, 5 };
var setB = new HashSet<int> { 4, 5, 6, 7, 8 };
var common = setA.GetCommon(setB);
Console.WriteLine(string.Join(", ", common)); // "4, 5"

// Get difference between two collections
var allUsers = new List<string> { "alice", "bob", "charlie", "david" };
var activeUsers = new List<string> { "alice", "charlie" };
var inactive = allUsers.GetDifference(activeUsers);
Console.WriteLine(string.Join(", ", inactive)); // "bob, david"

// Flatten a nested collection
var nested = new List<List<int>>
{
    new List<int> { 1, 2, 3 },
    new List<int> { 4, 5 },
    new List<int> { 6, 7, 8, 9 }
};
var flat = nested.Flatten();
Console.WriteLine(string.Join(", ", flat)); // "1, 2, 3, 4, 5, 6, 7, 8, 9"

// Shuffle a collection randomly
var deck = new List<string> { "Ace", "King", "Queen", "Jack", "10", "9" };
var shuffled = deck.Shuffle();
Console.WriteLine(string.Join(", ", shuffled));

// Remove duplicates while preserving order
var withDuplicates = new List<int> { 1, 2, 3, 2, 4, 1, 5, 3 };
var unique = withDuplicates.DistinctPreservingOrder();
Console.WriteLine(string.Join(", ", unique)); // "1, 2, 3, 4, 5"

// Group a collection by a key into a dictionary
var people = new List<(string Name, string Department)>
{
    ("Alice", "Engineering"),
    ("Bob", "Marketing"),
    ("Charlie", "Engineering"),
    ("David", "HR"),
    ("Eve", "Marketing")
};
var grouped = people.GroupByToDictionary(p => p.Department);
foreach (var kvp in grouped)
{
    Console.WriteLine($"{kvp.Key}: {string.Join(", ", kvp.Value.Select(p => p.Name))}");
}

// Split a collection based on a predicate
var numbers2 = new List<int> { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 };
var (even, odd) = numbers2.Partition(n => n % 2 == 0);
Console.WriteLine($"Even: {string.Join(", ", even)}"); // "2, 4, 6, 8, 10"
Console.WriteLine($"Odd: {string.Join(", ", odd)}"); // "1, 3, 5, 7, 9"

// Check if a collection is null or empty
List<string>? nullList = null;
bool isNullOrEmpty = nullList.IsNullOrEmpty();
Console.WriteLine(isNullOrEmpty); // true

var emptyList = new List<string>();
isNullOrEmpty = emptyList.IsNullOrEmpty();
Console.WriteLine(isNullOrEmpty); // true

// Check if a collection has items
var populatedList = new List<string> { "item1", "item2" };
bool hasItems = populatedList.HasItems();
Console.WriteLine(hasItems); // true

// Execute an action on each item
var colors = new List<string> { "red", "green", "blue" };
colors.ForEach(color => Console.WriteLine($"Color: {color}"));

// Execute an action on each item with index
var letters = new List<char> { 'a', 'b', 'c', 'd' };
letters.ForEach((letter, index) => Console.WriteLine($"Index {index}: {letter}"));
```

## ReflectionUtility

The `ReflectionUtility` class provides reflection-based utilities for type inspection, property access, method invocation, and attribute discovery. It simplifies common reflection patterns with strongly-typed methods that handle null safety, case-insensitive lookups, and error conditions gracefully. The utility is useful for dynamic configuration loading, plugin architectures, serialization frameworks, and testing utilities where runtime type inspection is required.

### Usage Examples

```csharp
using System;
using System.Linq;
using System.Reflection;
using DotnetServiceScaffold.Shared.Utilities;

// Define a sample class with attributes for demonstration
public class SampleEntity
{
    public string Name { get; set; } = string.Empty;
    public int Age { get; set; }
    public DateTime CreatedAt { get; set; }
    
    [Obsolete("Use newer method instead")]
    public void OldMethod() { }
    
    public void NewMethod() { }
}

// Get all public properties of a type
PropertyInfo[] properties = ReflectionUtility.GetPublicProperties(typeof(SampleEntity));
Console.WriteLine($"Found {properties.Length} properties");
// Output: Found 3 properties

// Get a property value
var entity = new SampleEntity { Name = "John", Age = 30, CreatedAt = DateTime.UtcNow };
string name = (string)ReflectionUtility.GetPropertyValue(entity, "Name")!;
Console.WriteLine(name); // Output: John

// Set a property value
bool setSuccess = ReflectionUtility.SetPropertyValue(entity, "Age", 31);
Console.WriteLine(setSuccess); // Output: True
Console.WriteLine(entity.Age); // Output: 31

// Work with attributes
bool hasObsolete = ReflectionUtility.HasAttribute<ObsoleteAttribute>(
    typeof(SampleEntity).GetMethod("OldMethod")!);
Console.WriteLine(hasObsolete); // Output: True

// Get all types in an assembly that inherit from a base class
var types = ReflectionUtility.GetTypesByBaseClass(
    Assembly.GetExecutingAssembly(),
    typeof(SampleEntity)
);
Console.WriteLine($"Found {types.Count()} types");

// Get all types that implement an interface
var interfaceTypes = ReflectionUtility.GetTypesByInterface(
    Assembly.GetExecutingAssembly(),
    typeof(IEquatable<>)
);

// Get all public methods
MethodInfo[] methods = ReflectionUtility.GetPublicMethods(typeof(SampleEntity));
Console.WriteLine($"Found {methods.Length} methods");

// Get a specific method
MethodInfo? method = ReflectionUtility.GetMethod(typeof(SampleEntity), "NewMethod");
Console.WriteLine(method?.Name); // Output: NewMethod

// Invoke a method
object? result = ReflectionUtility.InvokeMethod(entity, "NewMethod");
Console.WriteLine(result); // Output: (null - void method)

// Create an instance
object? instance = ReflectionUtility.CreateInstance(typeof(SampleEntity));
Console.WriteLine(instance?.GetType().Name); // Output: SampleEntity

// Work with nullable types
bool isNullable = ReflectionUtility.IsNullableType(typeof(int?));
Console.WriteLine(isNullable); // Output: True

Type? underlyingType = ReflectionUtility.GetUnderlyingType(typeof(int?));
Console.WriteLine(underlyingType?.Name); // Output: Int32

// Check if a type is a collection
bool isList = ReflectionUtility.IsCollectionType(typeof(System.Collections.Generic.List<string>));
Console.WriteLine(isList); // Output: True

bool isString = ReflectionUtility.IsCollectionType(typeof(string));
Console.WriteLine(isString); // Output: False

// Get collection element type
Type? elementType = ReflectionUtility.GetCollectionElementType(typeof(int[]));
Console.WriteLine(elementType?.Name); // Output: Int32

// Convert values between types
object? converted = ReflectionUtility.ConvertValue("42", typeof(int));
Console.WriteLine(converted); // Output: 42

// Get properties with a specific attribute
PropertyInfo[] obsoleteProps = ReflectionUtility.GetPropertiesWithAttribute<ObsoleteAttribute>(
    typeof(SampleEntity)
).ToArray();
Console.WriteLine($"Found {obsoleteProps.Length} properties with Obsolete attribute");
```

## HealthCheckRepositoryIntegrationTests

The `HealthCheckRepositoryIntegrationTests` class provides comprehensive integration tests for the `HealthCheckRepository`, validating all public members and edge cases. These tests verify that health check CRUD operations work correctly with the database, including adding health check results, retrieving results for specific services, getting the latest health check for a service, and deleting health check results.

### Usage Examples

```csharp
using System;
using System.Linq;
using System.Threading.Tasks;
using DotnetServiceScaffold.Domain.Models;
using DotnetServiceScaffold.Domain.Enums;
using DotnetServiceScaffold.Infrastructure.Data.Repository;
using FluentAssertions;
using Xunit;

// Initialize the health check repository (typically via dependency injection)
var healthCheckRepository = new HealthCheckRepository(dbContext);

// Create a new health check result for testing
var healthCheckResult = new HealthCheckResult
{
    ServiceId = Guid.NewGuid(),
    Status = HealthStatus.Healthy,
    CheckedAt = DateTime.UtcNow,
    ResponseTimeMs = 150,
    Details = "Service is responding normally"
};

// Test adding a health check result to the database
await healthCheckRepository.AddHealthCheckResultAsync(healthCheckResult);
await dbContext.SaveChangesAsync();

// Verify the health check result was added
var savedResult = await healthCheckRepository.GetHealthCheckResultsForServiceAsync(healthCheckResult.ServiceId);
savedResult.Should().ContainSingle();
savedResult.First().Status.Should().Be(HealthStatus.Healthy);

// Test retrieving all health check results for a specific service
var serviceId = healthCheckResult.ServiceId;
var allResults = await healthCheckRepository.GetHealthCheckResultsForServiceAsync(serviceId);
allResults.Should().NotBeEmpty();

// Test getting the latest health check result for a service
var latestResult = await healthCheckRepository.GetLatestHealthCheckResultForServiceAsync(serviceId);
latestResult.Should().NotBeNull();
latestResult.CheckedAt.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromSeconds(5));

// Test getting health check results when none exist for a service
var nonExistentServiceId = Guid.NewGuid();
var emptyResults = await healthCheckRepository.GetHealthCheckResultsForServiceAsync(nonExistentServiceId);
emptyResults.Should().BeEmpty();

// Test deleting a health check result
await healthCheckRepository.DeleteHealthCheckResultAsync(healthCheckResult.Id);
await dbContext.SaveChangesAsync();

// Verify the health check result was deleted
var deletedResult = await healthCheckRepository.GetHealthCheckResultsForServiceAsync(serviceId);
deletedResult.Should().BeEmpty();
```

## AuditLogRepositoryIntegrationTests

The `AuditLogRepositoryIntegrationTests` class provides comprehensive integration tests for the `AuditLogRepository`, validating all public members and edge cases. These tests verify that audit log CRUD operations work correctly with the database, including adding audit logs, retrieving logs by ID, updating existing logs, deleting logs, and handling scenarios with non-existent IDs.

### Usage Examples

```csharp
using System;
using System.Linq;
using System.Threading.Tasks;
using DotnetServiceScaffold.Domain.Models;
using DotnetServiceScaffold.Infrastructure.Data.Repository;
using FluentAssertions;
using Xunit;

// Initialize the audit log repository (typically via dependency injection)
var auditLogRepository = new AuditLogRepository(dbContext);

// Create a new audit log entry for testing
var auditLog = new AuditLog
{
    Id = Guid.NewGuid(),
    Action = "UserLogin",
    EntityType = "User",
    EntityId = Guid.NewGuid().ToString(),
    UserId = Guid.NewGuid(),
    Timestamp = DateTime.UtcNow,
    Details = "User logged in from web interface"
};

// Test adding an audit log to the database
await auditLogRepository.AddAsync(auditLog);
await dbContext.SaveChangesAsync();

// Verify the audit log was added
var savedAuditLog = await auditLogRepository.GetByIdAsync(auditLog.Id);
savedAuditLog.Should().NotBeNull();

## CompleteApiUsageExample

The `CompleteApiUsageExample` class serves as a comprehensive demonstration of the service scaffold's API capabilities. It provides a structured workflow for managing users, generating API keys, registering services, and monitoring health, metrics, and audit logs.

### Usage Example

```csharp
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

// Initialize the API client
var api = new CompleteApiUsageExample("http://localhost:5000");

try
{
    // 1. Register and Login
    var userId = await api.RegisterUserAsync("john.doe", "john@example.com", "SecurePassword123!");
    await api.LoginAsync("john.doe", "SecurePassword123!");

    // 2. Create API key and Register Service
    var apiKey = await api.CreateApiKeyAsync("MyService", new List<string> { "service:read" });
    var serviceId = await api.RegisterServiceAsync("PaymentService", "https://payments.internal:8443/health", userId);

    // 3. Monitor Service
    var services = await api.GetServicesAsync();
    var healthCheck = await api.PerformHealthCheckAsync(serviceId);
    var metrics = await api.GetMetricsAsync(serviceId);

    // 4. Lifecycle Management
    await api.DisableServiceAsync(serviceId);
    await api.EnableServiceAsync(serviceId);
    await api.ChangePasswordAsync(userId, "SecurePassword123!", "NewPassword456!");
}
catch (Exception ex)
{
    Console.Error.WriteLine($"API operation failed: {ex.Message}");
}
```
// Test updating an existing audit log
auditLog.Details = "User logged in from mobile app";
auditLogRepository.Update(auditLog);
await dbContext.SaveChangesAsync();

// Verify the update
var updatedAuditLog = await auditLogRepository.GetByIdAsync(auditLog.Id);
updatedAuditLog.Should().NotBeNull();
updatedAuditLog!.Details.Should().Be("User logged in from mobile app");

// Test getting all audit logs
var allAuditLogs = await auditLogRepository.GetAllAsync();
allAuditLogs.Should().NotBeNull().And.HaveCount(1);

// Test deleting an audit log
auditLogRepository.Delete(auditLog);
await dbContext.SaveChangesAsync();

// Verify the audit log was deleted
var deletedAuditLog = await auditLogRepository.GetByIdAsync(auditLog.Id);
deletedAuditLog.Should().BeNull();

// Test getting a non-existent audit log
var nonExistentAuditLog = await auditLogRepository.GetByIdAsync(Guid.NewGuid());
nonExistentAuditLog.Should().BeNull();
```

## ApiKeyRepositoryIntegrationTests

The `ApiKeyRepositoryIntegrationTests` class provides comprehensive integration tests for the `ApiKeyRepository`, validating all public members and edge cases. These tests verify that API key CRUD operations work correctly with the database, including adding, retrieving, updating, and deleting API keys, as well as handling error scenarios like duplicate prefixes and non-existent IDs.

### Usage Examples

```csharp
using System;
using System.Linq;
using System.Threading.Tasks;
using DotnetServiceScaffold.Domain.Models;
using DotnetServiceScaffold.Infrastructure.Data.Repository;
using FluentAssertions;
using Xunit;

// Initialize the API key repository (typically via dependency injection)
var apiKeyRepository = new ApiKeyRepository(dbContext);

// Create a new API key for testing
var newApiKey = new ApiKey
{
    Id = Guid.NewGuid(),
    KeyHash = "hashed_api_key_value_here",
    KeyPrefix = "sk_live_",
    UserId = Guid.Parse("550e8400-e29b-41d4-a716-446655440000"),
    ExpiresAt = DateTime.UtcNow.AddDays(90),
    CreatedAt = DateTime.UtcNow,
    UpdatedAt = DateTime.UtcNow
};

// Test adding an API key to the database
await apiKeyRepository.AddAsync(newApiKey);
await dbContext.SaveChangesAsync();

// Verify the API key was added
var retrievedApiKey = await apiKeyRepository.GetByIdAsync(newApiKey.Id);
retrievedApiKey.Should().NotBeNull();
retrievedApiKey!.KeyPrefix.Should().Be("sk_live_");

// Test updating an API key
retrievedApiKey.KeyPrefix = "sk_test_updated_";
apiKeyRepository.Update(retrievedApiKey);
await dbContext.SaveChangesAsync();

// Verify the update
var updatedApiKey = await apiKeyRepository.GetByIdAsync(newApiKey.Id);
updatedApiKey.Should().NotBeNull();
updatedApiKey!.KeyPrefix.Should().Be("sk_test_updated_");

// Test getting all API keys
var allApiKeys = await apiKeyRepository.GetAllAsync();
allApiKeys.Should().NotBeNull().And.HaveCount(1);

// Test deleting an API key
apiKeyRepository.Delete(retrievedApiKey);
await dbContext.SaveChangesAsync();

// Verify the API key was deleted
var deletedApiKey = await apiKeyRepository.GetByIdAsync(newApiKey.Id);
deletedApiKey.Should().BeNull();

// Test getting a non-existent API key
var nonExistentApiKey = await apiKeyRepository.GetByIdAsync(Guid.NewGuid());
nonExistentApiKey.Should().BeNull();
```

## ServiceRepositoryIntegrationTests

The `ServiceRepositoryIntegrationTests` class provides comprehensive integration tests for the `ServiceRepository`, validating all public members and edge cases. These tests verify that service registration CRUD operations work correctly with the database, including adding service registrations, retrieving service registrations by ID, updating service registrations, deleting service registrations, and handling scenarios with empty collections.

### Usage Examples

```csharp
using System;
using System.Threading.Tasks;
using DotnetServiceScaffold.Domain.Models;
using DotnetServiceScaffold.Domain.Enums;
using DotnetServiceScaffold.Infrastructure.Data.Repository;
using FluentAssertions;
using Xunit;

// Initialize the service repository (typically via dependency injection)
var serviceRepository = new ServiceRepository(dbContext);

// Create a new service registration for testing
var newService = new ServiceRegistration
{
    Name = "MyService",
    Description = "A test service for integration testing",
    BaseUrl = "https://api.example.com",
    Status = ServiceStatus.Active,
    CreatedAt = DateTime.UtcNow
};

// Test adding a service registration to the database
await serviceRepository.AddServiceRegistrationAsync(newService);

// Verify the service was added
var savedService = await serviceRepository.GetServiceRegistrationByIdAsync(newService.Id);
savedService.Should().NotBeNull();
savedService.Name.Should().Be("MyService");

// Test updating a service registration
savedService.Description = "Updated description for testing";
savedService.Status = ServiceStatus.Inactive;
await serviceRepository.UpdateServiceRegistrationAsync(savedService);

// Verify the update
var updatedService = await serviceRepository.GetServiceRegistrationByIdAsync(newService.Id);
updatedService.Should().NotBeNull();
updatedService.Description.Should().Be("Updated description for testing");

// Test getting all service registrations
var allServices = await serviceRepository.GetAllServiceRegistrationsAsync();
allServices.Should().HaveCount(1);

// Test deleting a service registration
await serviceRepository.DeleteServiceRegistrationAsync(newService.Id);

// Verify the service was deleted
var deletedService = await serviceRepository.GetServiceRegistrationByIdAsync(newService.Id);
deletedService.Should().BeNull();

// Test getting a non-existent service registration
var nonExistentService = await serviceRepository.GetServiceRegistrationByIdAsync(Guid.NewGuid());
nonExistentService.Should().BeNull();

// Test getting all service registrations when none exist
var emptyServices = await serviceRepository.GetAllServiceRegistrationsAsync();
emptyServices.Should().BeEmpty();
```

## NotificationService

The `NotificationService` is the application-level abstraction for sending notifications to users, email addresses, or alerting systems. It supports email, SMS, push, webhook, and Slack notification types through `INotificationService`. The current implementation validates requests, honors cancellation tokens, and logs delivery attempts; provider-specific delivery is not yet implemented, so its methods currently return `false` (or `0` for bulk sends).

### Key Methods

- `SendNotificationAsync` requests a notification for one user using a selected `NotificationType`.
- `SendEmailAsync` validates an email address and requests an HTML email.
- `SendBulkNotificationAsync` requests the same notification for multiple valid user IDs and returns the number successfully sent.
- `SendAlertAsync` requests an alert with a type, description, and optional details.

### Usage Example

```csharp
using System;
using System.Threading.Tasks;
using DotnetServiceScaffold.Application.Services;

public sealed class PasswordResetNotifier
{
    private readonly INotificationService _notifications;

    // INotificationService is registered by AddApplicationServices.
    public PasswordResetNotifier(INotificationService notifications)
    {
        _notifications = notifications;
    }

    public Task<bool> NotifyAsync(Guid userId, string resetLink) =>
        _notifications.SendNotificationAsync(
            userId,
            subject: "Password reset requested",
            message: $"Reset your password at {resetLink}",
            type: NotificationType.Email);
}
```

## AuditLog

The `AuditLog` class records audit trails for system actions performed by users, providing a comprehensive history of operations including user context, timestamps, IP addresses, and state changes. It tracks who performed an action, what was changed, when it occurred, and whether it succeeded, enabling compliance tracking, debugging, and security auditing across the application.

### Usage Examples

```csharp
using System;
using DotnetServiceScaffold.Domain.Models;

// Create an audit log entry for a user login action
var loginAudit = new AuditLog
{
    ActionName = "Login",
    EntityType = "User",
    EntityId = Guid.Parse("550e8400-e29b-41d4-a716-446655440000"),
    UserId = Guid.Parse("550e8400-e29b-41d4-a716-446655440001"),
    IpAddress = "192.168.1.100",
    UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36",
    Description = "User logged in from web browser",
    Status = "Success",
    OldValues = null,
    NewValues = null,
    CreatedAt = DateTime.UtcNow
};

// Generate a human-readable summary
string summary = loginAudit.GetSummary();
Console.WriteLine(summary);
// Output: "John Doe performed Login on User (550e8400-e29b-41d4-a716-446655440000) at 2026-07-16T14:30:45.1234567Z"

// Check if the action was successful
bool isSuccessful = loginAudit.WasSuccessful();
Console.WriteLine(isSuccessful); // true

// Get a formatted action description
string actionDescription = loginAudit.GetActionDescription();
Console.WriteLine(actionDescription); // "Logged in"

// Create an audit log for a data update with before/after values
var updateAudit = new AuditLog
{
    ActionName = "Update",
    EntityType = "ServiceRegistration",
    EntityId = Guid.Parse("123e4567-e89b-12d3-a456-426614174000"),
    UserId = Guid.Parse("550e8400-e29b-41d4-a716-446655440001"),
    OldValues = "{\"Status\":\"Unhealthy\",\"Description\":\"Service is down\"}",
    NewValues = "{\"Status\":\"Healthy\",\"Description\":\"Service restored\"}",
    IpAddress = "10.0.0.5",
    UserAgent = "ServiceScaffold/2.1.0",
    Description = "Service status updated from Unhealthy to Healthy",
    Status = "Success",
    CreatedAt = DateTime.UtcNow
};

string updateSummary = updateAudit.GetSummary();
Console.WriteLine(updateSummary);
// Output: "John Doe performed Update on ServiceRegistration (123e4567-e89b-12d3-a456-426614174000) at 2026-07-16T14:31:12.4567890Z"

// Check if update was successful
bool updateSuccessful = updateAudit.WasSuccessful();
Console.WriteLine(updateSuccessful); // true

// Get the action description for update
string updateDescription = updateAudit.GetActionDescription();
Console.WriteLine(updateDescription); // "Updated"
```

## DateTimeUtility

The `DateTimeUtility` class provides utility methods for common date/time operations including age calculation, relative time formatting, business hours checking, and various datetime boundary calculations. All methods work with UTC dates for consistency and provide flexible reference date parameters for testing scenarios.

### Usage Examples

```csharp
using System;
using DotnetServiceScaffold.Shared.Utilities;

// Calculate age from birth date
var birthDate = new DateTime(1990, 5, 15);
int age = DateTimeUtility.CalculateAge(birthDate);
Console.WriteLine($"Age: {age} years"); // Age: 36 years

// Calculate age as of a specific date (for testing)
var referenceDate = new DateTime(2026, 7, 16);
int ageAsOfDate = DateTimeUtility.CalculateAge(birthDate, referenceDate);
Console.WriteLine($"Age as of {referenceDate:yyyy-MM-dd}: {ageAsOfDate} years");

// Get relative time formatting
var pastDate = DateTime.UtcNow.AddHours(-2);
string? relativePast = DateTimeUtility.GetRelativeTime(pastDate);
Console.WriteLine(relativePast); // "2 hours ago"

var futureDate = DateTime.UtcNow.AddDays(3);
string? relativeFuture = DateTimeUtility.GetRelativeTime(futureDate);
Console.WriteLine(relativeFuture); // "3 days from now"

// Check if current time is within business hours (Monday-Friday, 9am-5pm UTC)
bool isBusinessHours = DateTimeUtility.IsBusinessHours(DateTime.UtcNow);
Console.WriteLine($"Is business hours: {isBusinessHours}");

// Get start/end of day boundaries
var now = DateTime.UtcNow;
DateTime startOfDay = DateTimeUtility.GetStartOfDay(now);
DateTime endOfDay = DateTimeUtility.GetEndOfDay(now);
Console.WriteLine($"Start of day: {startOfDay}");
Console.WriteLine($"End of day: {endOfDay}");

// Get start of week (Monday)
DateTime startOfWeek = DateTimeUtility.GetStartOfWeek(now);
Console.WriteLine($"Start of week: {startOfWeek:yyyy-MM-dd}");

// Get start of month
DateTime startOfMonth = DateTimeUtility.GetStartOfMonth(now);
Console.WriteLine($"Start of month: {startOfMonth:yyyy-MM-dd}");

// Check if a date is in the past, future, or today
var yesterday = DateTime.UtcNow.AddDays(-1);
var tomorrow = DateTime.UtcNow.AddDays(1);

Console.WriteLine($"Yesterday is past: {DateTimeUtility.IsPast(yesterday)}"); // true
Console.WriteLine($"Tomorrow is future: {DateTimeUtility.IsFuture(tomorrow)}"); // true
Console.WriteLine($"Today is today: {DateTimeUtility.IsToday(now)}"); // true

// Parse ISO 8601 duration string
TimeSpan duration = DateTimeUtility.ParseIsoDuration("P3DT4H5M6S");
Console.WriteLine($"Duration: {duration}"); // 3.04:05:06
```

## EncryptionUtility

The `EncryptionUtility` class provides cryptographic operations for secure password handling, data encryption, and message authentication. It includes methods for hashing passwords with PBKDF2, AES-256-GCM encryption/decryption, generating secure random tokens, and computing HMAC-SHA256 signatures. All cryptographic operations use .NET's built-in security libraries with proper key sizes and authenticated encryption modes.

### Usage Examples

```csharp
using System;
using System.Text;
using DotnetServiceScaffold.Shared.Utilities;

// Hash a password for secure storage
string password = "MySecurePassword123!";
string hashedPassword = EncryptionUtility.HashPassword(password);
Console.WriteLine($"Hashed password: {hashedPassword}");

// Verify a password against stored hash
bool isValid = EncryptionUtility.VerifyPassword(password, hashedPassword);
Console.WriteLine($"Password verification: {(isValid ? "Valid" : "Invalid")}");

// Generate a secure AES-256 key (32 bytes)
byte[] aesKey = EncryptionUtility.GenerateRandomBytes(32);

// Encrypt sensitive data
string sensitiveData = "Sensitive user information";
string encryptedData = EncryptionUtility.EncryptAes(sensitiveData, aesKey);
Console.WriteLine($"Encrypted data: {encryptedData}");

// Decrypt the data
string decryptedData = EncryptionUtility.DecryptAes(encryptedData, aesKey);
Console.WriteLine($"Decrypted data: {decryptedData}");

// Generate a secure random token for session management
string secureToken = EncryptionUtility.GenerateSecureToken(32);
Console.WriteLine($"Secure token: {secureToken}");

// Compute HMAC-SHA256 signature for API request signing
string apiKey = "your-secret-api-key";
string requestBody = "{\"userId\": 123}";
string signature = EncryptionUtility.ComputeHmacSha256(requestBody, apiKey);
Console.WriteLine($"HMAC signature: {signature}");

// Compute SHA256 hash for checksums
string fileContent = "file content to hash";
string fileHash = EncryptionUtility.ComputeSha256(fileContent);
Console.WriteLine($"File hash: {fileHash}");
```

### Usage Examples

```csharp
using System;
using System.Threading.Tasks;
using DotnetServiceScaffold.Shared.Utilities;

// Measure synchronous operation execution time
long syncElapsedMs = PerformanceUtility.MeasureMs(() =>
{
    // Simulate work
    for (int i = 0; i < 1000000; i++)
    {
        var x = i * 2;
    }
});
Console.WriteLine($"Synchronous operation took {syncElapsedMs}ms");

// Measure synchronous operation with result and execution time
var (result, elapsedMs) = PerformanceUtility.MeasureMs(() =>
{
    // Simulate work that returns a value
    Task.Delay(50).Wait();
    return "Operation completed";
});
Console.WriteLine($"Result: {result}, Time: {elapsedMs}ms");

// Measure asynchronous operation execution time
long asyncElapsedMs = await PerformanceUtility.MeasureMsAsync(async () =>
{
    await Task.Delay(100);
});
Console.WriteLine($"Asynchronous operation took {asyncElapsedMs}ms");

// Measure asynchronous operation with result and execution time
var (asyncResult, asyncTimeMs) = await PerformanceUtility.MeasureMsAsync(async () =>
{
    await Task.Delay(75);
    return 42;
});
Console.WriteLine($"Async result: {asyncResult}, Time: {asyncTimeMs}ms");

// Get current memory usage in MB
double memoryUsageMb = PerformanceUtility.GetMemoryUsageMb();
Console.WriteLine($"Current memory usage: {memoryUsageMb:F2}MB");

// Get detailed memory statistics
var memoryStats = PerformanceUtility.GetMemoryStats();
Console.WriteLine($"Working set: {memoryStats.WorkingSetMb:F2}MB, " +
                 $"Private memory: {memoryStats.PrivateMemoryMb:F2}MB, " +
                 $"Peak working set: {memoryStats.PeakWorkingSetMb:F2}MB");

// Get CPU usage percentage
double cpuUsage = PerformanceUtility.GetCpuUsagePercent();
Console.WriteLine($"Current CPU usage: {cpuUsage:F1}%");

// Get garbage collection statistics
await Task.Delay(100); // Give GC a chance to run
var gcStats = PerformanceUtility.GetGcStats();
Console.WriteLine($"GC Collections - Gen0: {gcStats.Gen0Collections}, " +
                 $"Gen1: {gcStats.Gen1Collections}, " +
                 $"Gen2: {gcStats.Gen2Collections}");

// Format elapsed time for display
string formattedTime = PerformanceUtility.FormatElapsedTime(syncElapsedMs);
Console.WriteLine($"Formatted time: {formattedTime}");

// Format bytes for display
string formattedBytes = PerformanceUtility.FormatBytes(1024 * 1024);
Console.WriteLine($"Formatted bytes: {formattedBytes}");

// Retry with exponential backoff (useful for transient failures)
int attemptCount = 0;
var retryResult = await PerformanceUtility.RetryWithBackoffAsync(async () =>
{
    attemptCount++;
    if (attemptCount < 3)
    {
        throw new InvalidOperationException("Temporary failure");
    }
    return "Success after retries";
}, maxAttempts: 5, initialDelayMs: 100);
Console.WriteLine($"Retry result: {retryResult}, Attempts: {attemptCount}");

// Access instance properties for detailed monitoring
var perfInstance = new PerformanceUtility();
Console.WriteLine($"Working set: {perfInstance.WorkingSetMb:F2}MB");
Console.WriteLine($"Private memory: {perfInstance.PrivateMemoryMb:F2}MB");
Console.WriteLine($"Peak working set: {perfInstance.PeakWorkingSetMb:F2}MB");
Console.WriteLine($"Gen0 collections: {perfInstance.Gen0Collections}");
Console.WriteLine($"Gen1 collections: {perfInstance.Gen1Collections}");
Console.WriteLine($"Gen2 collections: {perfInstance.Gen2Collections}");
```

## HealthCheckService

`HealthCheckService` (`src/Application/Services/HealthCheckService.cs`) runs HTTP GET health checks for registered services and persists each result. It records response time and HTTP status, updates the registered service after a success or failure, and exposes health history and summary information. Disabled or unknown services are rejected; timeouts and HTTP request failures are recorded as health-check results.

### Key Methods

- `PerformHealthCheckAsync` checks the configured health endpoint and records the result.
- `GetServiceHealthHistoryAsync` returns the most recent results for a service.
- `GetServiceSuccessRateAsync` calculates the percentage of healthy results within a time window.
- `GetServiceHealthStatusAsync` returns the service's current status, or `"Disabled"` when monitoring is disabled.
- `GetFailedChecksAsync` returns failures from a configurable number of recent hours.
- `CreateHealthCheckResultAsync` records a result supplied by an external monitor or another caller.
- `CleanupOldResultsAsync` removes results older than the configured retention period for every registered service.

### Usage Example

```csharp
using System;
using System.Linq;
using System.Threading.Tasks;
using DotnetServiceScaffold.Application.Services;
using Microsoft.Extensions.DependencyInjection;

// Program.cs registers IHealthCheckService as a typed HTTP client.
var healthCheckService = serviceProvider.GetRequiredService<IHealthCheckService>();

var serviceId = Guid.Parse("550e8400-e29b-41d4-a716-446655440000");
var healthResult = await healthCheckService.PerformHealthCheckAsync(serviceId);
Console.WriteLine($"Health check status: {healthResult.Status} in {healthResult.ResponseTimeMs}ms");

var healthHistory = await healthCheckService.GetServiceHealthHistoryAsync(serviceId);
Console.WriteLine($"Found {healthHistory.Count()} historical health checks");

var successRate = await healthCheckService.GetServiceSuccessRateAsync(serviceId, minutesBack: 60);
Console.WriteLine($"Service success rate: {successRate}%");
```

## ServiceManagementServiceTests

The `ServiceManagementServiceTests` class provides comprehensive unit tests for the `ServiceManagementService` class, validating all public members and edge cases. These tests cover service registration, retrieval, activation state changes, success rate calculations, and error handling scenarios including validation exceptions, service not found scenarios, and owner validation.

### Usage Examples

```csharp
using System;
using System.Threading.Tasks;
using DotnetServiceScaffold.Application.Services;
using DotnetServiceScaffold.Domain.Models;
using NSubstitute;
using Xunit;

// Arrange: Initialize mock dependencies
var serviceRepository = Substitute.For<IServiceRepository>();
var userRepository = Substitute.For<IUserRepository>();
var auditService = Substitute.For<IAuditService>();
var logger = Substitute.For<ILogger<ServiceManagementService>>();

var serviceManagementService = new ServiceManagementService(
    serviceRepository,
    userRepository,
    auditService,
    logger
);

// Act & Assert: Register a new service with valid inputs
var serviceName = "NewService";
var endpoint = "http://newservice.com";
var healthCheckUrl = "http://newservice.com/health";
var ownerId = Guid.NewGuid();
var owner = new User { Id = ownerId, Username = "testuser" };

userRepository.GetByIdAsync(ownerId).Returns(owner);
serviceRepository.GetByNameAsync(serviceName).Returns((ServiceRegistration)null);
serviceRepository.AddAsync(Arg.Any<ServiceRegistration>()).Returns(ci => ci.Arg<ServiceRegistration>());

var registeredService = await serviceManagementService.RegisterServiceAsync(serviceName, endpoint, healthCheckUrl, ownerId);

Assert.NotNull(registeredService);
Assert.Equal(serviceName, registeredService.ServiceName);
Assert.Equal(endpoint, registeredService.Endpoint);
Assert.Equal(healthCheckUrl, registeredService.HealthCheckUrl);
Assert.Equal(ownerId, registeredService.OwnerId);

// Act & Assert: Disable a service for maintenance
var serviceId = registeredService.Id;
var service = new ServiceRegistration { Id = serviceId, ServiceName = serviceName, IsActive = true };
serviceRepository.GetByIdAsync(serviceId).Returns(service);
serviceRepository.UpdateAsync(Arg.Any<ServiceRegistration>()).Returns(ci => ci.Arg<ServiceRegistration>());

var disabledService = await serviceManagementService.DisableServiceAsync(serviceId, "Scheduled maintenance");

Assert.False(disabledService.IsActive);
Assert.Equal("Scheduled maintenance", disabledService.DeactivationReason);

// Act & Assert: Get service success rate
var serviceWithMetrics = new ServiceRegistration { 
    Id = serviceId, 
    ServiceName = serviceName, 
    TotalRequests = 100, 
    SuccessfulRequests = 95 
};
serviceRepository.GetByIdAsync(serviceId).Returns(serviceWithMetrics);

var successRate = await serviceManagementService.GetServiceSuccessRateAsync(serviceId);

Assert.Equal(95m, successRate);

// Act & Assert: Enable a previously disabled service
var disabledServiceWithReason = new ServiceRegistration { 
    Id = serviceId, 
    ServiceName = serviceName, 
    IsActive = false, 
    DeactivationReason = "Old maintenance reason" 
};
serviceRepository.GetByIdAsync(serviceId).Returns(disabledServiceWithReason);

var enabledService = await serviceManagementService.EnableServiceAsync(serviceId);

Assert.True(enabledService.IsActive);
Assert.Null(enabledService.DeactivationReason);

// Act & Assert: Unregister a service
var serviceToDelete = new ServiceRegistration { 
    Id = serviceId, 
    ServiceName = serviceName, 
    OwnerId = ownerId 
};
serviceRepository.GetByIdAsync(serviceId).Returns(serviceToDelete);
serviceRepository.DeleteAsync(serviceId).Returns(Task.CompletedTask);

await serviceManagementService.UnregisterServiceAsync(serviceId);

await serviceRepository.Received(1).DeleteAsync(serviceId);
```

## FeatureFlagServiceTests

The `FeatureFlagServiceTests` class provides comprehensive unit tests for the `FeatureFlagService` class, validating all public members and edge cases. These tests ensure feature flag functionality works correctly across different scenarios including enabling/disabling features, rollout percentage configuration, and feature registration.

### Usage Examples

```csharp
using System;
using System.Linq;
using DotnetServiceScaffold.Application.Services;
using Microsoft.Extensions.Logging;
using NSubstitute;

// Initialize the feature flag service with a logger
var logger = Substitute.For<ILogger<FeatureFlagService>>();
var featureFlagService = new FeatureFlagService(logger);

// Register a new feature with default enabled state
featureFlagService.RegisterFeature("new_dashboard", "Enables the new dashboard interface");

// Check if a feature is enabled
bool isDashboardEnabled = featureFlagService.IsEnabled("new_dashboard");
Console.WriteLine($"New dashboard enabled: {isDashboardEnabled}");

// Enable a feature
featureFlagService.EnableFeature("new_dashboard");
bool isEnabledAfterEnable = featureFlagService.IsEnabled("new_dashboard");
Console.WriteLine($"Feature enabled after EnableFeature: {isEnabledAfterEnable}");

// Disable a feature
featureFlagService.DisableFeature("new_dashboard");
bool isDisabledAfterDisable = featureFlagService.IsEnabled("new_dashboard");
Console.WriteLine($"Feature enabled after DisableFeature: {isDisabledAfterDisable}");

// Set rollout percentage for gradual feature rollout
featureFlagService.SetRolloutPercentage("new_dashboard", 50);
var flag = featureFlagService.GetFlag("new_dashboard");
Console.WriteLine($"Rollout percentage: {flag?.RolloutPercentage}%");

// Register a feature with specific enabled state
featureFlagService.RegisterFeature("experimental_api", "Experimental API endpoints", enabled: false);
bool isExperimentalEnabled = featureFlagService.IsEnabled("experimental_api");
Console.WriteLine($"Experimental API enabled: {isExperimentalEnabled}");

// Get all registered flags
var allFlags = featureFlagService.GetAllFlags().ToList();
Console.WriteLine($"Total registered flags: {allFlags.Count}");
foreach (var f in allFlags)
{
    Console.WriteLine($"- {f.Name}: {(f.IsEnabled ? "Enabled" : "Disabled")}");
}
```

## HealthCheckServiceTests

The `HealthCheckServiceTests` class provides comprehensive unit tests for the `HealthCheckService` class, ensuring that health monitoring functionality works correctly across various scenarios. These tests validate health check operations, error handling, and repository interactions, providing confidence in the reliability of the health monitoring system.

### Usage Examples

```csharp
using System;
using System.Threading.Tasks;
using DotnetServiceScaffold.Application.Services;
using DotnetServiceScaffold.Domain.Enums;
using NSubstitute;
using Xunit;

// Arrange: Initialize test dependencies
var healthCheckRepository = Substitute.For<IHealthCheckRepository>();
var serviceRepository = Substitute.For<IServiceRepository>();
var httpClient = new HttpClient();
var logger = Substitute.For<ILogger<HealthCheckService>>();
var healthCheckService = new HealthCheckService(healthCheckRepository, serviceRepository, httpClient, logger);

// Test: PerformHealthCheckAsync with healthy service
var healthyServiceId = Guid.NewGuid();

healthCheckRepository.GetByIdAsync(healthyServiceId).Returns(new ServiceRegistration
{
    Id = healthyServiceId,
    ServiceName = "Test Service",
    IsEnabled = true,
    TimeoutSeconds = 5
});

healthCheckRepository.AddAsync(Arg.Any<HealthCheckResult>()).Returns(Task.CompletedTask);

// Act: Perform health check
var result = await healthCheckService.PerformHealthCheckAsync(healthyServiceId);

// Assert: Verify result
Assert.Equal(HealthStatus.Healthy, result.Status);

// Test: GetServiceHealthHistoryAsync to retrieve historical health data
var history = await healthCheckService.GetServiceHealthHistoryAsync(healthyServiceId, count: 20);
Assert.Empty(history); // No history yet

// Test: GetServiceSuccessRateAsync to calculate success metrics
var successRate = await healthCheckService.GetServiceSuccessRateAsync(healthyServiceId, minutesBack: 60);
Assert.Equal(100m, successRate); // 100% success rate with no failures

// Test: GetServiceHealthStatusAsync to check current status
var status = await healthCheckService.GetServiceHealthStatusAsync(healthyServiceId);
Assert.Equal("Healthy", status);

// Test: GetFailedChecksAsync to find recent failures
var failedChecks = await healthCheckService.GetFailedChecksAsync(healthyServiceId, hoursBack: 24);
Assert.Empty(failedChecks);

// Test: CreateHealthCheckResultAsync for manual health check recording
var manualResult = await healthCheckService.CreateHealthCheckResultAsync(
    healthyServiceId,
    statusCode: 200,
    responseTimeMs: 125,
    errorMessage: null
);
Assert.Equal(HealthStatus.Healthy, manualResult.Status);
Assert.Equal(125, manualResult.ResponseTimeMs);

// Test: CleanupOldResultsAsync to remove old health check data
await healthCheckService.CleanupOldResultsAsync(daysToKeep: 30);
```

## ServiceManagementService

The `ServiceManagementService` coordinates service registration and lifecycle operations. It validates new registrations and their owners, persists service data through `IServiceRepository`, records registration and lifecycle actions through `IAuditService`, and logs operational events. Consumers should depend on `IServiceManagementService` so repository and audit concerns remain behind the application-service boundary.

### Key Methods

- `RegisterServiceAsync` validates the service name and URLs, verifies the owner, rejects duplicate names, persists the registration, and writes an audit entry.
- `GetServiceAsync`, `GetServiceByNameAsync`, `GetServicesByOwnerAsync`, and `GetAllServicesAsync` retrieve registered services.
- `UpdateServiceAsync` validates and persists changes while updating the registration timestamp.
- `DisableServiceAsync` and `EnableServiceAsync` change availability and record audit entries; `UnregisterServiceAsync` disables and removes a registration.
- `GetUnhealthyServicesAsync` returns registrations considered unhealthy by the repository.
- `GetServiceSuccessRateAsync` returns the registration's success-rate percentage, or `100` when it has no recorded requests.

### Usage Example

```csharp
using System;
using System.Threading;
using System.Threading.Tasks;
using DotnetServiceScaffold.Application.Services;

public sealed class ServiceProvisioner
{
    private readonly IServiceManagementService _services;

    public ServiceProvisioner(IServiceManagementService services)
    {
        _services = services;
    }

    public async Task<Guid> ProvisionAsync(
        Guid ownerId,
        CancellationToken cancellationToken = default)
    {
        var registration = await _services.RegisterServiceAsync(
            serviceName: "orders-api",
            endpoint: "https://orders.example.com",
            healthCheckUrl: "https://orders.example.com/health",
            ownerId,
            cancellationToken);

        var saved = await _services.GetServiceAsync(
            registration.Id,
            cancellationToken);

        return saved?.Id
            ?? throw new InvalidOperationException("Registration was not found.");
    }
}
```

## FeatureFlagService

The `FeatureFlagService` provides runtime feature flag management to enable/disable features dynamically without code changes or redeployment. It supports global feature toggling, per-user feature rollout for A/B testing, and gradual feature deployment through percentage-based rollouts. The service maintains audit trails with creation and modification timestamps, enabling comprehensive tracking of feature state changes across the application lifecycle.

### Usage Examples

```csharp
using System;
using System.Linq;
using DotnetServiceScaffold.Application.Services;

// Initialize the feature flag service (typically via dependency injection)
var featureFlagService = new FeatureFlagService(logger);

// Check if a feature is enabled globally
bool isAuditLoggingEnabled = featureFlagService.IsEnabled("audit_logging");
Console.WriteLine($"Audit logging enabled: {isAuditLoggingEnabled}");

// Check if a feature is enabled for a specific user (A/B testing support)
var userId = Guid.Parse("550e8400-e29b-41d4-a716-446655440000");
bool isFeatureEnabledForUser = featureFlagService.IsEnabledForUser("advanced_analytics", userId);
Console.WriteLine($"Advanced analytics enabled for user: {isFeatureEnabledForUser}");

// Enable a feature at runtime
featureFlagService.EnableFeature("advanced_analytics");
Console.WriteLine("Advanced analytics feature enabled");

// Disable a feature at runtime
featureFlagService.DisableFeature("rate_limiting");
Console.WriteLine("Rate limiting feature disabled");

// Set rollout percentage for gradual feature deployment (e.g., 50% of users)
featureFlagService.SetRolloutPercentage("advanced_analytics", 50);
Console.WriteLine("Advanced analytics rollout set to 50%");

// Register a new feature flag
featureFlagService.RegisterFeature("new_dashboard", "Enable the new dashboard interface", false);
Console.WriteLine("New dashboard feature registered");

// Get all feature flags
var allFlags = featureFlagService.GetAllFlags().ToList();
Console.WriteLine($"Total feature flags: {allFlags.Count}");
foreach (var flag in allFlags)
{
    Console.WriteLine($"  {flag.Name}: {flag.Description} (Enabled: {flag.IsEnabled}, Rollout: {flag.RolloutPercentage}%)");
}

// Get a specific feature flag
var specificFlag = featureFlagService.GetFlag("webhooks");
if (specificFlag != null)
{
    Console.WriteLine($"Webhooks flag found: Enabled={specificFlag.IsEnabled}, Created={specificFlag.CreatedAt}");
}
```

## Application Services

### AuditService

The `AuditService` provides audit logging, compliance tracking, and activity monitoring for the application. It records successful and failed actions with UTC timestamps, optional user and entity context, and descriptive details. Stored entries can be retrieved by ID, user, entity, recency, or failure status, and old entries can be removed according to a retention period.

#### Key Methods

- `LogActionAsync` records a successful action and its related user, entity, and description.
- `LogFailedActionAsync` records a failed action and the reason it failed.
- `GetAuditLogAsync` retrieves one audit entry by ID.
- `GetUserAuditLogsAsync` and `GetEntityAuditLogsAsync` retrieve entries associated with a user or entity.
- `GetRecentLogsAsync` and `GetFailedActionsAsync` retrieve recent activity or recent failures.
- `CleanupOldLogsAsync` deletes entries older than the specified retention period (90 days by default).

#### Usage Example

```csharp
using System;
using System.Linq;
using System.Threading.Tasks;
using DotnetServiceScaffold.Application.Services;

// AuditService is registered as IAuditService in Program.cs.
// Its repository and logger dependencies are normally supplied by dependency injection.
var auditService = new AuditService(auditLogRepository, logger);

// Log a successful user action
await auditService.LogActionAsync(
    userId: Guid.Parse("550e8400-e29b-41d4-a716-446655440000"),
    action: "Update",
    entityType: "User",
    entityId: Guid.Parse("550e8400-e29b-41d4-a716-446655440001"),
    description: "User profile updated with new email address"
);

// Log a failed action with reason
await auditService.LogFailedActionAsync(
    userId: Guid.Parse("550e8400-e29b-41d4-a716-446655440000"),
    action: "Delete",
    entityType: "User",
    reason: "Insufficient permissions to delete system user"
);

// Retrieve audit logs for a specific user
var userAuditLogs = await auditService.GetUserAuditLogsAsync(
    userId: Guid.Parse("550e8400-e29b-41d4-a716-446655440000"),
    count: 100
);
Console.WriteLine($"Found {userAuditLogs.Count()} audit logs for user");

// Get audit logs for a specific entity (e.g., a service registration)
var entityAuditLogs = await auditService.GetEntityAuditLogsAsync(
    entityType: "ServiceRegistration",
    entityId: Guid.Parse("123e4567-e89b-12d3-a456-426614174000")
);
foreach (var log in entityAuditLogs)
{
    Console.WriteLine($"{log.CreatedAt:yyyy-MM-dd HH:mm:ss} - {log.ActionName}: {log.Description}");
}

// Get recent audit logs for monitoring dashboard
var recentLogs = await auditService.GetRecentLogsAsync(count: 50);
Console.WriteLine($"Last {recentLogs.Count()} actions recorded");

// Get failed actions for error tracking
var failedActions = await auditService.GetFailedActionsAsync(count: 20);
Console.WriteLine($"Found {failedActions.Count()} failed actions");

// Retrieve a specific audit log by ID
var specificLog = await auditService.GetAuditLogAsync(
    logId: Guid.Parse("550e8400-e29b-41d4-a716-446655440002")
);
if (specificLog != null)
{
    Console.WriteLine($"Action: {specificLog.ActionName}, Status: {specificLog.Status}");
}

// Clean up old audit logs (keep logs for 90 days)
await auditService.CleanupOldLogsAsync(daysToKeep: 90);
Console.WriteLine("Old audit logs cleaned up");
```

## UserRepositoryTests

The `UserRepositoryTests` class provides comprehensive unit tests for the `UserRepository` class, verifying all CRUD operations and edge cases. It tests user creation, retrieval by ID and username, updates, and deletions, ensuring the repository correctly interacts with the database layer and handles both success and failure scenarios.

### Usage Examples

```csharp
using System;
using DotnetServiceScaffold.Domain.Models;
using DotnetServiceScaffold.Infrastructure.Data.Repository;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

// Initialize an in-memory database for testing
var connection = new SqliteConnection("DataSource=:memory:");
connection.Open();

var dbContextOptions = new DbContextOptionsBuilder<ServiceScaffoldDbContext>()
    .UseSqlite(connection)
    .Options;

// Create database schema
using var context = new ServiceScaffoldDbContext(dbContextOptions);
context.Database.EnsureCreated();

// Create repository instance
var userRepository = new UserRepository(context);

// Test adding a user
var newUser = new User
{
    Id = Guid.NewGuid(),
    Username = "testuser",
    Email = "test@example.com",
    FullName = "Test User"
};

await userRepository.AddUserAsync(newUser);

// Test getting user by ID
var retrievedUser = await userRepository.GetUserByIdAsync(newUser.Id);
Console.WriteLine(retrievedUser?.Username); // "testuser"

// Test getting user by username
var userByUsername = await userRepository.GetUserByUsernameAsync("testuser");
Console.WriteLine(userByUsername?.Email); // "test@example.com"

// Test updating user
retrievedUser.FullName = "Updated User";
await userRepository.UpdateUserAsync(retrievedUser);

// Test deleting user
await userRepository.DeleteUserAsync(newUser.Id);

// Clean up
connection.Close();
connection.Dispose();
```

## ConfigurationService

The `ConfigurationService` provides centralized management of application and service configurations, enabling runtime configuration retrieval and modification. It supports both system-wide and service-specific configurations, with type-safe methods for retrieving common configuration types (integers, booleans, strings, TimeSpans). The service handles configuration validation, audit logging, and provides comprehensive error handling for configuration operations.

### Usage Examples

```csharp
using System;
using System.Threading.Tasks;
using DotnetServiceScaffold.Application.Services;
using DotnetServiceScaffold.Domain.Models;

// Initialize the configuration service (typically via dependency injection)
var configurationService = new ConfigurationService(configRepository, logger);

// Get a configuration by key (system-wide)
var timeoutConfig = await configurationService.GetConfigurationAsync("API_TIMEOUT_SECONDS");
if (timeoutConfig != null)
{
    Console.WriteLine($"API timeout: {timeoutConfig.Value}");
}

// Get a configuration for a specific service
var serviceId = Guid.Parse("550e8400-e29b-41d4-a716-446655440000");
var serviceConfig = await configurationService.GetConfigurationAsync("MAX_CONNECTIONS", serviceId);
if (serviceConfig != null)
{
    Console.WriteLine($"Service max connections: {serviceConfig.Value}");
}

// Set a new configuration value
var newConfig = await configurationService.SetConfigurationAsync(
    key: "FEATURE_NEW_DASHBOARD",
    value: "true",
    configType: "boolean",
    description: "Enables the new dashboard interface"
);
Console.WriteLine($"Created configuration: {newConfig.Key} = {newConfig.Value}");

// Update an existing configuration
var updatedConfig = await configurationService.SetConfigurationAsync(
    key: "API_TIMEOUT_SECONDS",
    value: "60",
    configType: "integer"
);
Console.WriteLine($"Updated configuration: {updatedConfig.Key} = {updatedConfig.Value}");

// Get typed configuration values
int timeoutSeconds = await configurationService.GetConfigIntAsync("API_TIMEOUT_SECONDS", defaultValue: 30);
Console.WriteLine($"API timeout: {timeoutSeconds} seconds");

bool isFeatureEnabled = await configurationService.GetConfigBoolAsync("FEATURE_NEW_DASHBOARD", defaultValue: false);
Console.WriteLine($"New dashboard enabled: {isFeatureEnabled}");

string apiKey = await configurationService.GetConfigStringAsync("EXTERNAL_API_KEY", defaultValue: "");
Console.WriteLine($"API key configured: {(string.IsNullOrEmpty(apiKey) ? "Not set" : "Configured")}");

TimeSpan maintenanceWindow = await configurationService.GetConfigTimeSpanAsync("MAINTENANCE_WINDOW", TimeSpan.FromHours(2));
Console.WriteLine($"Maintenance window: {maintenanceWindow.TotalHours} hours");

// Get all configurations
var allConfigs = await configurationService.GetAllConfigurationsAsync();
Console.WriteLine($"Total configurations: {allConfigs.Count()}");

// Get configurations for a specific service
var serviceConfigs = await configurationService.GetServiceConfigurationsAsync(serviceId);
Console.WriteLine($"Service configurations: {serviceConfigs.Count()}");

// Delete a configuration
await configurationService.DeleteConfigurationAsync("OLD_FEATURE_FLAG");
Console.WriteLine("Configuration deleted successfully");
```

## LogContextServiceTests

The `LogContextServiceTests` class provides comprehensive unit tests for the `LogContextService` class, verifying all public members and edge cases. It tests correlation ID management, user ID tracking, custom property storage, context scoping with disposable contexts, and validation of input parameters, ensuring the logging context utilities work correctly across different scenarios.

### Usage Examples

```csharp
using DotnetServiceScaffold.Infrastructure.Logging;

// Create a new LogContextService instance for testing
var logContextService = new LogContextService();

// Test CorrelationId property
logContextService.CorrelationId = "req-12345";
Console.WriteLine(logContextService.CorrelationId); // "req-12345"

// Test UserId property  
logContextService.UserId = "user-42";
Console.WriteLine(logContextService.UserId); // "user-42"

// Test AddProperty method for custom properties
logContextService.AddProperty("TenantId", "tenant-A");
logContextService.AddProperty("RequestId", "req-67890");

// Test GetProperties method to retrieve all set values
var properties = logContextService.GetProperties();
Console.WriteLine(properties["CorrelationId"]); // "req-12345"
Console.WriteLine(properties["UserId"]); // "user-42"
Console.WriteLine(properties["TenantId"]); // "tenant-A"
Console.WriteLine(properties["RequestId"]); // "req-67890"

// Test PushProperties method to create a disposable context scope
using (var context = logContextService.PushProperties())
{
    // Properties are scoped to this context
    logContextService.CorrelationId = "scoped-req-999";
    Console.WriteLine(logContextService.CorrelationId); // "scoped-req-999"
}

// After disposing the context, original values are restored
Console.WriteLine(logContextService.CorrelationId); // "req-12345" (restored)

// Test that AddProperty throws when key is null
try
{
    logContextService.AddProperty(null!, "value");
}
catch (ArgumentException ex)
{
    Console.WriteLine($"ArgumentException thrown as expected: {ex.Message}");
}

// Test that AddProperty overwrites existing keys
logContextService.AddProperty("Key", "first-value");
Console.WriteLine(logContextService.GetProperties()["Key"]); // "first-value"

logContextService.AddProperty("Key", "second-value");
Console.WriteLine(logContextService.GetProperties()["Key"]); // "second-value" (overwritten)
```

## CacheBenchmarks

`CacheBenchmarks` contains a set of BenchmarkDotNet benchmarks that also expose their public members for ad‑hoc usage. It demonstrates typical in‑memory cache operations such as reading, writing, checking existence, and the get‑or‑set pattern against an `InMemoryCacheService`.

### Usage Example

```csharp
using System;
using System.Threading.Tasks;
using DotnetServiceScaffold.Benchmarks;

public static async Task Main()
{
    var benchmarks = new CacheBenchmarks();

    // Initialise the in‑memory cache with some data
    await benchmarks.Setup();

    // Cache hit – should return the pre‑populated list
    var hitResult = await benchmarks.CacheHit();
    Console.WriteLine($"Cache hit returned {hitResult?.Services?.Count ?? 0} services.");

    // Cache miss – returns null
    var missResult = await benchmarks.CacheMiss();
    Console.WriteLine($"Cache miss returned {(missResult == null ? "null" : "data")}.");

    // Write a new entry
    await benchmarks.CacheSet();

    // Check if a key exists
    bool exists = await benchmarks.Exists();
    Console.WriteLine($"Key 'services:all' exists: {exists}");

    // GetOrSet hot path (cache hit, factory not invoked)
    var hotResult = await benchmarks.GetOrSetHit();

    // GetOrSet cold path (cache miss, factory invoked)
    var coldResult = await benchmarks.GetOrSetMiss();

    // Example of iterating over the cached services
    if (hitResult?.Services != null)
    {
        foreach (var svc in hitResult.Services)
        {
            Console.WriteLine($"{svc.Id} - {svc.Name} (Healthy: {svc.IsHealthy})");
        }
    }

    // Clean up resources
    benchmarks.Cleanup();
}
```

The example uses the real public members of `CacheBenchmarks` (`Setup`, `Cleanup`, `CacheHit`, `CacheMiss`, `CacheSet`, `Exists`, `GetOrSetHit`, `GetOrSetMiss`) and the `CachedService` properties (`Id`, `Name`, `IsHealthy`) to illustrate typical cache interactions.

## InMemoryCacheService

The `InMemoryCacheService` provides a lightweight, in-memory caching implementation using `ConcurrentDictionary` for single-node deployments or development environments. It supports automatic expiration of cached entries, pattern-based removal, and efficient synchronous operations on cache hits to minimize overhead. The service automatically cleans up expired entries on a configurable interval and provides methods for common cache operations including get, set, check existence, and bulk operations.

### Usage Example

```csharp
using System;
using System.Threading.Tasks;
using DotnetServiceScaffold.Infrastructure.Caching;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

// Setup dependency injection
var services = new ServiceCollection();
services.AddLogging(configure => configure.AddConsole());

var serviceProvider = services.BuildServiceProvider();

// Resolve the cache service
var cacheService = serviceProvider.GetRequiredService<InMemoryCacheService>();

// Cache a value with 5-minute expiration
var userData = new { Id = 1, Name = "John Doe", Email = "john@example.com" };
await cacheService.SetAsync("user:1:profile", userData, TimeSpan.FromMinutes(5));

// Retrieve a cached value
var cachedUser = await cacheService.GetAsync<object>("user:1:profile");
if (cachedUser != null)
{
Console.WriteLine($"Retrieved user: {cachedUser.Name}");
}

// Check if a key exists
bool exists = await cacheService.ExistsAsync("user:1:profile");
Console.WriteLine($"Key exists: {exists}");

// Get value or set it using a factory (cache-aside pattern)
var serviceConfig = await cacheService.GetOrSetAsync(
"service:config",
async () => 
{
// Expensive operation - only called if cache misses
await Task.Delay(100);
return new { Timeout = 30, Retries = 3, Enabled = true };
},
TimeSpan.FromHours(1)
);

Console.WriteLine($"Service config: Timeout={serviceConfig?.Timeout}, Retries={serviceConfig?.Retries}");

// Remove a specific key
await cacheService.RemoveAsync("user:1:profile");

// Remove all keys matching a pattern (e.g., all user sessions)
await cacheService.RemoveByPatternAsync("user:*:sessions");

// Clear the entire cache
await cacheService.ClearAsync();

// Access cache metadata
var entry = cacheService.GetAsync<object>("some:key").Result;
if (entry != null)
{
Console.WriteLine($"Value created at: {entry.CreatedAt}");
Console.WriteLine($"Value expires at: {entry.ExpiresAt}");
}
```

## ConfigurationRepository

The `ConfigurationRepository` provides data access methods for application and service configurations, allowing for easy retrieval, existence checking, and management of configuration settings stored in the database. It leverages `ServiceScaffoldDbContext` to perform these operations and includes built-in logging for transparency and debugging.

### Usage Example

```csharp
using System;
using System.Threading.Tasks;
using DotnetServiceScaffold.Domain.Models;
using DotnetServiceScaffold.Infrastructure.Data.Repository;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

// Setup dependency injection
var services = new ServiceCollection();
services.AddDbContext<ServiceScaffoldDbContext>(options =>
    options.UseSqlite("Data Source=service-scaffold.db"));
services.AddLogging(configure => configure.AddConsole());

var serviceProvider = services.BuildServiceProvider();

// Resolve the configuration repository
var configRepository = new ConfigurationRepository(
    serviceProvider.GetRequiredService<ServiceScaffoldDbContext>(),
    serviceProvider.GetRequiredService<ILogger<ConfigurationRepository>>());

var serviceId = Guid.NewGuid();

// Get a configuration by key and service ID
var config = await configRepository.GetByKeyAsync("FEATURE_FLAG_X", serviceId);

// Check if a configuration key exists
bool exists = await configRepository.KeyExistsAsync("API_TIMEOUT", serviceId);

// Get all configurations for a service
var configs = await configRepository.GetByServiceIdAsync(serviceId);

// Delete a configuration by key
await configRepository.DeleteByKeyAsync("API_TIMEOUT", serviceId);
```


## ServiceCollectionExtensions

The `ServiceCollectionExtensions` class provides extension methods for registering infrastructure and application services in the dependency injection container. It centralizes service configuration for better maintainability and consistency across the application, including application services, integration services, caching, background services, and API authentication.

## HttpContextExtensions

The `HttpContextExtensions` class provides extension methods for `HttpContext` that simplify common HTTP request and response operations. It includes helpers for extracting user information from claims, working with authentication headers, checking request characteristics, and manipulating response headers. These extensions are particularly useful in ASP.NET Core controllers and middleware where direct access to HTTP context properties is needed.

### Usage Examples

```csharp
using System;
using System.Security.Claims;
using DotnetServiceScaffold.Presentation.Extensions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

// Create a mock HttpContext with user claims
var context = new DefaultHttpContext();
context.User = new ClaimsPrincipal(new ClaimsIdentity(new[]
{
    new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
    new Claim(ClaimTypes.Email, "user@example.com"),
    new Claim(ClaimTypes.Name, "johndoe"),
    new Claim("custom_claim", "custom_value")
}, "TestAuth"));

context.Request.Scheme = "https";
context.Request.Host = new HostString("api.example.com");
context.Request.Path = "/api/users";
context.Request.QueryString = new QueryString("?page=1&limit=10");
context.Request.Headers["User-Agent"] = "Mozilla/5.0 (Windows NT 10.0; Win64; x64)";
context.Request.Headers["X-Forwarded-For"] = "192.168.1.100,10.0.0.5";
context.Request.ContentType = "application/json";

// Get user information from claims
Guid? userId = context.GetUserId();
string? userEmail = context.GetUserEmail();
string? userName = context.GetUserName();

// Check if user has a specific claim
bool hasCustomClaim = context.HasClaim("custom_claim");

// Get the raw authorization header
string? authHeader = context.GetAuthorizationHeader();

// Check if request is from localhost
bool isLocalhost = context.IsLocalhost();

// Get the full request URL
string requestUrl = context.GetRequestUrl();
```

## AuditLogController

The `AuditLogController` provides API endpoints for querying and retrieving audit trail data. It enables compliance tracking, security investigations, and monitoring by exposing endpoints to list audit logs with filtering capabilities, retrieve specific audit log entries by ID, and get audit logs filtered by user. The controller requires authentication and returns paginated responses with comprehensive error handling.

### Usage Examples

```csharp
using System;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using DotnetServiceScaffold.Presentation.Controllers;

// Initialize HTTP client with authentication
var httpClient = new HttpClient();
httpClient.BaseAddress = new Uri("https://api.example.com");
httpClient.DefaultRequestHeaders.Authorization = 
    new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "your-auth-token-here");

// List audit logs with optional filtering (date range, action type, pagination)
var listResponse = await httpClient.GetAsync(
    "/api/auditlog?fromDate=2026-01-01&toDate=2026-07-17&action=Update&page=1&pageSize=50");

if (listResponse.IsSuccessStatusCode)
{
    var listResult = await listResponse.Content.ReadFromJsonAsync<PagedAuditLogResponse>();
    Console.WriteLine($"Found {listResult?.TotalCount} audit logs across {listResult?.TotalPages} pages");
    foreach (var log in listResult?.Data ?? new List<AuditLogDto>())
    {
        Console.WriteLine($"[{log.CreatedAt:yyyy-MM-dd}] {log.ActionName} on {log.EntityType}: {log.Description}");
    }
}

// Get a specific audit log by ID
var logId = Guid.Parse("550e8400-e29b-41d4-a716-446655440000");
var getResponse = await httpClient.GetAsync($"/api/auditlog/{logId}");

if (getResponse.IsSuccessStatusCode)
{
    var getResult = await getResponse.Content.ReadFromJsonAsync<AuditLogDto>();
    Console.WriteLine($"Retrieved audit log: {getResult?.ActionName} by user {getResult?.UserId}");
}

// Get audit logs for a specific user (last 30 days by default)
var userId = Guid.Parse("550e8400-e29b-41d4-a716-446655440001");
var userResponse = await httpClient.GetAsync($"/api/auditlog/user/{userId}?days=7");

if (userResponse.IsSuccessStatusCode)
{
    var userLogs = await userResponse.Content.ReadFromJsonAsync<List<AuditLogDto>>();
    Console.WriteLine($"Found {userLogs?.Count} audit logs for user {userId} in last 7 days");
}

// Define response types for deserialization
public record PagedAuditLogResponse(
    List<AuditLogDto> Data,
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPages
);

public record AuditLogDto(
    Guid Id,
    Guid? UserId,
    string? ActionName,
    string? EntityType,
    string? Description,
    DateTime CreatedAt
);
```

## MetricsController

The `MetricsController` provides API endpoints for monitoring application health and performance characteristics through metrics collection. It exposes endpoints to retrieve all metrics, filter metrics by category, reset metrics to zero, and get summary statistics including counts of counters, gauges, timers, and unique metric categories. The controller requires authentication and provides comprehensive error handling with appropriate HTTP status codes.

## HealthCheckController

The `HealthCheckController` provides API endpoints for service health monitoring and management. It enables performing immediate health checks on registered services, retrieving health check history, getting current health status with success rates, and accessing failed health checks for troubleshooting. The controller handles service not found scenarios and provides appropriate HTTP status codes for all operations.

### Usage Examples

```csharp
using System;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using DotnetServiceScaffold.Presentation.Controllers;

// Initialize HTTP client with authentication
var httpClient = new HttpClient();
httpClient.BaseAddress = new Uri("https://api.example.com");
httpClient.DefaultRequestHeaders.Authorization =
    new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "your-auth-token-here");

// Perform immediate health check on a service
var serviceId = Guid.Parse("550e8400-e29b-41d4-a716-446655440000");
var checkResponse = await httpClient.PostAsync($"/api/healthcheck/{serviceId}/check", null);

if (checkResponse.IsSuccessStatusCode)
{
    var checkResult = await checkResponse.Content.ReadFromJsonAsync<HealthCheckResponse>();
    Console.WriteLine($"Health check successful: {checkResult?.Data?.Status} in {checkResult?.Data?.ResponseTimeMs}ms");
}

// Get recent health check history for a service
var historyResponse = await httpClient.GetAsync($"/api/healthcheck/{serviceId}/history?count=50");

if (historyResponse.IsSuccessStatusCode)
{
    var historyResult = await historyResponse.Content.ReadFromJsonAsync<HealthHistoryResponse>();
    Console.WriteLine($"Found {historyResult?.Count} historical health checks");
}

// Get current health status with success rate
var statusResponse = await httpClient.GetAsync($"/api/healthcheck/{serviceId}/status");

if (statusResponse.IsSuccessStatusCode)
{
    var statusResult = await statusResponse.Content.ReadFromJsonAsync<HealthStatusResponse>();
    Console.WriteLine($"Current status: {statusResult?.Data?.Status}, Success rate: {statusResult?.Data?.SuccessRate}");
}

// Get failed health checks in the last 24 hours
var failuresResponse = await httpClient.GetAsync($"/api/healthcheck/{serviceId}/failures?hoursBack=24");

if (failuresResponse.IsSuccessStatusCode)
{
    var failuresResult = await failuresResponse.Content.ReadFromJsonAsync<FailedChecksResponse>();
    Console.WriteLine($"Found {failuresResult?.Count} failed checks in last 24 hours");
}

// Define response types for deserialization
public record HealthCheckResponse(bool Success, HealthCheckData? Data);
public record HealthCheckData(Guid Id, string Status, int HttpStatusCode, long ResponseTimeMs, DateTime CheckedAt, string? ErrorMessage);

public record HealthHistoryResponse(bool Success, int Count, HealthCheckData[]? Data);

public record HealthStatusResponse(bool Success, HealthStatusData? Data);
public record HealthStatusData(string Status, string SuccessRate, DateTime Timestamp);

public record FailedChecksResponse(bool Success, int Count, HealthCheckData[]? Data);
```

## UserController

The `UserController` provides API endpoints for user management and authentication operations. It handles user registration, login, profile retrieval, password changes, and account unlocking. The controller uses the `IUserService` for business logic and returns appropriate HTTP status codes with structured response objects containing success status and data payloads.

### Usage Examples

```csharp
using System;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using DotnetServiceScaffold.Presentation.Controllers;

// Initialize HTTP client with authentication
var httpClient = new HttpClient();
httpClient.BaseAddress = new Uri("https://api.example.com");
httpClient.DefaultRequestHeaders.Authorization = 
    new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "your-auth-token-here");

// Register a new user
var registerResponse = await httpClient.PostAsJsonAsync("/api/user/register", new
{
    Email = "john.doe@example.com",
    FullName = "John Doe",
    Password = "SecurePassword123!"
});

if (registerResponse.IsSuccessStatusCode)
{
    var registerResult = await registerResponse.Content.ReadFromJsonAsync<RegisterResponse>();
    Console.WriteLine($"User registered successfully: {registerResult?.Data?.UserId}");
}

// Login with existing user credentials
var loginResponse = await httpClient.PostAsJsonAsync("/api/user/login", new
{
    Email = "john.doe@example.com",
    Password = "SecurePassword123!"
});

if (loginResponse.IsSuccessStatusCode)
{
    var loginResult = await loginResponse.Content.ReadFromJsonAsync<LoginResponse>();
    Console.WriteLine($"User logged in: {loginResult?.Data?.UserId}, Last login: {loginResult?.Data?.LastLoginAt}");
}

// Get user profile by ID
var userId = Guid.Parse("550e8400-e29b-41d4-a716-446655440000");
var userResponse = await httpClient.GetAsync($"/api/user/{userId}");

if (userResponse.IsSuccessStatusCode)
{
    var userResult = await userResponse.Content.ReadFromJsonAsync<UserResponse>();
    Console.WriteLine($"User found: {userResult?.Data?.Email}, Active: {userResult?.Data?.IsActive}");
}

// Change user password
var changePasswordResponse = await httpClient.PostAsJsonAsync($"/api/user/{userId}/change-password", new
{
    OldPassword = "SecurePassword123!",
    NewPassword = "NewSecurePassword456!"
});

if (changePasswordResponse.IsSuccessStatusCode)
{
    var passwordResult = await changePasswordResponse.Content.ReadFromJsonAsync<ChangePasswordResponse>();
    Console.WriteLine("Password changed successfully");
}

// Unlock a user account
var unlockResponse = await httpClient.PostAsync($"/api/user/{userId}/unlock", null);

if (unlockResponse.IsSuccessStatusCode)
{
    var unlockResult = await unlockResponse.Content.ReadFromJsonAsync<UnlockResponse>();
    Console.WriteLine("User account unlocked successfully");
}

// Define response types for deserialization
public record RegisterResponse(bool Success, UserData? Data);
public record LoginResponse(bool Success, UserData? Data);
public record UserResponse(bool Success, UserData? Data);
public record ChangePasswordResponse(bool Success, string? Message);
public record UnlockResponse(bool Success, string? Message);

public record UserData(
    Guid UserId,
    string Email,
    string FullName,
    bool IsActive,
    DateTime CreatedAt,
    DateTime? LastLoginAt,
    int ApiKeyCount
);
```

### Usage Examples

```csharp
using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading.Tasks;
using DotnetServiceScaffold.Presentation.Controllers;

// Initialize HTTP client with authentication
var httpClient = new HttpClient();
httpClient.BaseAddress = new Uri("https://api.example.com");
httpClient.DefaultRequestHeaders.Authorization = 
    new AuthenticationHeaderValue("Bearer", "your-auth-token-here");

// Get all metrics
var response = await httpClient.GetAsync("/api/metrics");
if (response.IsSuccessStatusCode)
{
    var metricsData = await response.Content.ReadAsStringAsync();
    Console.WriteLine($"Retrieved {metricsData.Count} metrics");
}

// Get metrics by category (e.g., "http", "database", "cache")
var categoryResponse = await httpClient.GetAsync("/api/metrics/category/http");
if (categoryResponse.IsSuccessStatusCode)
{
    var categoryMetrics = await categoryResponse.Content.ReadAsStringAsync();
    Console.WriteLine($"HTTP metrics: {categoryMetrics}");
}

// Get metrics summary statistics
var summaryResponse = await httpClient.GetAsync("/api/metrics/summary");
if (summaryResponse.IsSuccessStatusCode)
{
    var summary = await summaryResponse.Content.ReadAsStringAsync();
    Console.WriteLine($"Metrics summary: {summary}");
}

// Reset metrics (requires Admin role)
var resetResponse = await httpClient.PostAsync("/api/metrics/reset", null);
if (resetResponse.IsSuccessStatusCode || resetResponse.StatusCode == System.Net.HttpStatusCode.NoContent)
{
    Console.WriteLine("Metrics reset successfully");
}
```

### Usage Examples

```csharp
using System;
using System.Security.Claims;
using DotnetServiceScaffold.Presentation.Extensions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

// Create a mock HttpContext with user claims
var context = new DefaultHttpContext();
context.User = new ClaimsPrincipal(new ClaimsIdentity(new[]
{
    new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
    new Claim(ClaimTypes.Email, "user@example.com"),
    new Claim(ClaimTypes.Name, "johndoe"),
    new Claim("custom_claim", "custom_value")
}, "TestAuth"));

context.Request.Scheme = "https";
context.Request.Host = new HostString("api.example.com");
context.Request.Path = "/api/users";
context.Request.QueryString = new QueryString("?page=1&limit=10");
context.Request.Headers["User-Agent"] = "Mozilla/5.0 (Windows NT 10.0; Win64; x64)";
context.Request.Headers["X-Forwarded-For"] = "192.168.1.100,10.0.0.5";
context.Request.ContentType = "application/json";
context.Request.Headers.Authorization = "Bearer eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9...";
context.Request.Headers["X-Api-Key"] = "sk_live_abc123xyz789";

// Get user information from claims
Guid? userId = context.GetUserId();
Console.WriteLine($"User ID: {userId}"); // User ID: [guid]

string? userEmail = context.GetUserEmail();
Console.WriteLine($"User Email: {userEmail}"); // User Email: user@example.com

string? username = context.GetUsername();
Console.WriteLine($"Username: {username}"); // Username: johndoe

bool isAuthenticated = context.IsAuthenticated();
Console.WriteLine($"Is Authenticated: {isAuthenticated}"); // Is Authenticated: true

// Get specific claim value
string? customClaim = context.GetClaim("custom_claim");
Console.WriteLine($"Custom Claim: {customClaim}"); // Custom Claim: custom_value

// Check if user has a specific claim
bool hasClaim = context.HasClaim(ClaimTypes.Email, "user@example.com");
Console.WriteLine($"Has email claim: {hasClaim}"); // Has email claim: true

// Get client IP address (handles reverse proxies)
string? clientIp = context.GetClientIpAddress();
Console.WriteLine($"Client IP: {clientIp}"); // Client IP: 192.168.1.100

// Get authentication tokens
string? bearerToken = context.GetBearerToken();
Console.WriteLine($"Bearer Token: {bearerToken?.Substring(0, 10)}..."); // Bearer Token: eyJhbGciO...

string? apiKey = context.GetApiKey();
Console.WriteLine($"API Key: {apiKey}"); // API Key: sk_live_abc123xyz789

// Get request information
string? userAgent = context.GetUserAgent();
Console.WriteLine($"User Agent: {userAgent}"); // User Agent: Mozilla/5.0...

string contentType = context.GetContentType();
Console.WriteLine($"Content Type: {contentType}"); // Content Type: application/json

bool isSecure = context.IsSecureConnection();
Console.WriteLine($"Is Secure: {isSecure}"); // Is Secure: true

// Get full request URL
string fullUrl = context.GetFullUrl();
Console.WriteLine($"Full URL: {fullUrl}"); // Full URL: https://api.example.com/api/users?page=1&limit=10

// Check if client accepts JSON
bool acceptsJson = context.AcceptsJson();
Console.WriteLine($"Accepts JSON: {acceptsJson}"); // Accepts JSON: true

// Check if request is from a browser
bool isFromBrowser = context.IsFromBrowser();
Console.WriteLine($"Is from browser: {isFromBrowser}"); // Is from browser: true

// Set response headers
context.SetResponseHeader("X-Request-Id", Guid.NewGuid().ToString());
context.SetResponseHeader("Cache-Control", "no-cache");

// Add response headers (preserves existing values)
context.AddResponseHeader("X-Custom-Header", "custom-value");

// Set response content type
context.SetResponseContentType("application/json");
```

## RateLimitingMiddleware

The `RateLimitingMiddleware` implements a token bucket algorithm for rate limiting HTTP requests to prevent abuse and ensure fair usage. It applies different rate limits for authenticated versus anonymous users, with configurable thresholds per minute. The middleware tracks request counts per client identifier (IP address or user ID) and returns HTTP 429 responses when limits are exceeded, including `Retry-After` headers for clients to implement proper backoff strategies.

### Usage Examples

```csharp
using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading.Tasks;
using DotnetServiceScaffold.Presentation.Middleware;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// Configure rate limiting in Program.cs
var builder = WebApplication.CreateBuilder(args);

// Configure rate limiting options
builder.Services.Configure<RateLimitOptions>(options =>
{
    options.AnonymousRequestsPerMinute = 60;      // 1 request/second for anonymous users
    options.AuthenticatedRequestsPerMinute = 300; // 5 requests/second for authenticated users
});

// Add rate limiting middleware
builder.Services.AddRateLimiting();

var app = builder.Build();

// Use rate limiting middleware
app.UseMiddleware<RateLimitingMiddleware>();

// Configure other middleware and endpoints
app.MapGet("/api/health", () => "OK")
   .RequireRateLimiting(0); // Exclude health check from rate limiting

app.MapGet("/api/users", (HttpContext context) => "User data")
   .RequireAuthorization();

app.Run();

// Example HTTP client usage with rate limiting awareness
public class ApiClient
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<ApiClient> _logger;
    
    public ApiClient(HttpClient httpClient, ILogger<ApiClient> logger)
    {
        _httpClient = httpClient;
        _logger = logger;
        _httpClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }
    
    public async Task<string> GetUserDataAsync(string userId, string apiKey)
    {
        try
        {
            var response = await _httpClient.GetAsync($"/api/users/{userId}");
            
            // Check rate limit headers
            if (response.Headers.TryGetValues("X-RateLimit-Remaining", out var remainingHeaders))
            {
                var remaining = int.Parse(remainingHeaders.First());
                _logger.LogInformation("Rate limit remaining: {Remaining}", remaining);
                
                if (remaining <= 5) // Warn when close to limit
                {
                    _logger.LogWarning("Approaching rate limit! Only {Remaining} requests remaining", remaining);
                }
            }
            
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync();
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
        {
            // Handle 429 response
            var retryAfter = response.Headers.RetryAfter?.Delta?.TotalSeconds ?? 60;
            _logger.LogWarning("Rate limited! Retry after {RetryAfter} seconds", retryAfter);
            
            await Task.Delay(TimeSpan.FromSeconds(retryAfter));
            return await GetUserDataAsync(userId, apiKey); // Retry after delay
        }
    }
}
```

## Repository

The `Repository<T>` class is a generic repository implementation that provides standard CRUD operations for Entity Framework Core entities. It abstracts common database operations like retrieving entities by ID, getting all entities, adding, updating, and deleting entities, checking existence, and saving changes. The repository includes built-in logging and error handling for robust data access operations.

### Usage Example

```csharp
using System;
using System.Linq;
using System.Threading.Tasks;
using DotnetServiceScaffold.Domain.Models;
using DotnetServiceScaffold.Infrastructure.Data.Repository;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

// Setup dependency injection with DbContext
var services = new ServiceCollection();
services.AddDbContext<ServiceScaffoldDbContext>(options =>
    options.UseSqlite("Data Source=service-scaffold.db"));
services.AddLogging(configure => configure.AddConsole());

var serviceProvider = services.BuildServiceProvider();

// Resolve the repository for a specific entity type
var userRepository = serviceProvider.GetRequiredService<Repository<User>>();

// Add a new user
var newUser = new User
{
    Id = Guid.NewGuid(),
    Username = "johndoe",
    Email = "john.doe@example.com",
    CreatedAt = DateTime.UtcNow
};
var addedUser = await userRepository.AddAsync(newUser);
Console.WriteLine($"Added user: {addedUser.Id}");

// Get a user by ID
var existingUser = await userRepository.GetByIdAsync(addedUser.Id);
if (existingUser != null)
{
    Console.WriteLine($"Retrieved user: {existingUser.Username}");
}

// Check if a user exists
bool userExists = await userRepository.ExistsAsync(addedUser.Id);
Console.WriteLine($"User exists: {userExists}");

// Get all users
var allUsers = await userRepository.GetAllAsync();
Console.WriteLine($"Total users: {allUsers.Count()}");

// Update a user
if (existingUser != null)
{
    existingUser.Email = "john.doe.updated@example.com";
    var updatedUser = await userRepository.UpdateAsync(existingUser);
    Console.WriteLine($"Updated user email to: {updatedUser.Email}");
}

// Delete a user
await userRepository.DeleteAsync(addedUser.Id);
Console.WriteLine("User deleted successfully");

// Save changes explicitly (though AddAsync/UpdateAsync/DeleteAsync call this internally)
await userRepository.SaveChangesAsync();
```

This example demonstrates how to use the `Repository<T>` class for common CRUD operations with proper dependency injection setup, error handling through the repository's built-in logging, and type-safe operations for any entity type.

## UpstreamCluster

The `UpstreamCluster` class represents a single upstream cluster tracked by the sidecar proxy in a service mesh environment. It contains health status information for a group of backend hosts that serve identical traffic, enabling circuit breaker patterns and load balancing decisions. Each cluster tracks the number of healthy vs total hosts, endpoint resolution, and circuit breaker state to determine overall cluster health.

### Usage Examples

```csharp
using System;
using DotnetServiceScaffold.Domain.Models;

// Create an upstream cluster for a payment processing service
var paymentCluster = new UpstreamCluster
{
    Name = "payment-service-cluster",
    Endpoint = "https://payment-service.internal:8443",
    HealthyHosts = 3,
    TotalHosts = 4
};

// Calculate cluster health percentage
decimal healthPercent = paymentCluster.GetHealthPercent();
Console.WriteLine($"Payment cluster health: {healthPercent}%");
// Output: Payment cluster health: 75%

// Check if circuit breaker is open (no healthy hosts)
bool isCircuitOpen = paymentCluster.CircuitBreakerOpen;
Console.WriteLine($"Circuit breaker open: {isCircuitOpen}");
// Output: Circuit breaker open: False

// Update cluster status after health check
paymentCluster.HealthyHosts = 4; // All hosts healthy
paymentCluster.TotalHosts = 4;

// Recalculate health after update
healthPercent = paymentCluster.GetHealthPercent();
Console.WriteLine($"Updated payment cluster health: {healthPercent}%");
// Output: Updated payment cluster health: 100%

// Create a degraded cluster with some unhealthy hosts
var userCluster = new UpstreamCluster
{
    Name = "user-service-cluster",
    Endpoint = "https://user-service.internal:8080",
    HealthyHosts = 2,
    TotalHosts = 5
};

// Check if circuit breaker should trip (fewer than 50% healthy)
bool shouldTrip = userCluster.CircuitBreakerOpen;
Console.WriteLine($"Circuit breaker should trip: {shouldTrip}");
// Output: Circuit breaker should trip: False

// Calculate health for monitoring dashboard
Console.WriteLine($"Cluster {userCluster.Name}: {userCluster.GetHealthPercent()}% healthy ({userCluster.HealthyHosts}/{userCluster.TotalHosts} hosts)");
// Output: Cluster user-service-cluster: 40% healthy (2/5 hosts)
```

## UserRepository

The `UserRepository` provides data access methods for user management operations. It handles user retrieval by email, filtering users by status (active/locked), email existence checks, and loading users with their associated API keys. This repository is typically used by authentication services, user management APIs, and any component that needs to work with user data.

### Usage Example

```csharp
using System;
using System.Linq;
using System.Threading.Tasks;
using DotnetServiceScaffold.Domain.Models;
using DotnetServiceScaffold.Infrastructure.Data.Repository;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

// Setup dependency injection with DbContext
var services = new ServiceCollection();
services.AddDbContext<ServiceScaffoldDbContext>(options =>
    options.UseSqlite("Data Source=service-scaffold.db"));
services.AddLogging(configure => configure.AddConsole());

var serviceProvider = services.BuildServiceProvider();

// Resolve the user repository
var userRepository = new UserRepository(
    serviceProvider.GetRequiredService<ServiceScaffoldDbContext>(),
    serviceProvider.GetRequiredService<ILogger<UserRepository>>());

var userId = Guid.NewGuid();

// Get a user by email
var user = await userRepository.GetByEmailAsync("user@example.com");
if (user != null)
{
    Console.WriteLine($"Found user: {user.Username}");
}

// Check if an email exists
bool emailExists = await userRepository.EmailExistsAsync("user@example.com");
Console.WriteLine($"Email exists: {emailExists}");

// Get all active users
var activeUsers = await userRepository.GetActiveUsersAsync();
Console.WriteLine($"Active users: {activeUsers.Count()}");

// Get all locked users
var lockedUsers = await userRepository.GetLockedUsersAsync();
Console.WriteLine($"Locked users: {lockedUsers.Count()}");

// Get a user with their API keys (for authentication scenarios)
var userWithKeys = await userRepository.GetWithApiKeysAsync(userId);
if (userWithKeys != null)
{
    Console.WriteLine($"User has {userWithKeys.ApiKeys.Count} API keys");
}
```

## DeploymentConfiguration

The `DeploymentConfiguration` class provides deployment utilities for generating production-ready configuration files including systemd service units, Caddy reverse proxy configurations, environment files, and comprehensive deployment guides. It centralizes deployment best practices for .NET applications running on Linux with systemd and Caddy, enabling consistent and repeatable deployments across different environments.

### Usage Example

```csharp
using DotnetServiceScaffold.Infrastructure.Configuration;

// Create deployment options with custom configuration
var options = new DeploymentOptions
{
    ServiceName = "user-api",
    ServiceDescription = "User Management API Service",
    ServiceUser = "apiuser",
    ApplicationPath = "/opt/user-api",
    DataPath = "/var/lib/user-api",
    LogPath = "/var/log/user-api",
    ServerDomain = "api.example.com",
    ApplicationPort = 5001,
    DotnetPath = "/usr/bin/dotnet",
    ServiceVersion = "2.1.0"
};

// Generate systemd service unit file
string systemdService = DeploymentConfiguration.GenerateSystemdServiceUnit(options);
Console.WriteLine("Systemd Service Unit:");
Console.WriteLine(systemdService);

// Generate Caddy reverse proxy configuration
string caddyConfig = DeploymentConfiguration.GenerateCaddyConfiguration(options);
Console.WriteLine("Caddy Configuration:");
Console.WriteLine(caddyConfig);

// Generate environment file for systemd
string envFile = DeploymentConfiguration.GenerateEnvironmentFile(options);
Console.WriteLine("Environment File:");
Console.WriteLine(envFile);

// Generate comprehensive deployment guide
string deploymentGuide = DeploymentConfiguration.GenerateDeploymentGuide(options);
Console.WriteLine("Deployment Guide:");
Console.WriteLine(deploymentGuide);
```

## ExceptionExtensions

The `ExceptionExtensions` class provides utility methods for working with exceptions, enabling robust error handling, debugging, and logging. These extensions simplify common patterns like extracting full error messages, checking exception types, determining retryability, and formatting error responses for APIs. The methods handle exception chains and provide safe defaults for user-facing messages.

### Usage Example

```csharp
using DotnetServiceScaffold.Shared.Extensions;
using System;
using System.IO;
using System.Net;
using System.Net.Http;

// Example exception chain for demonstration
try
{
    // Simulate a chain of exceptions
    throw new InvalidOperationException("Database operation failed",
        new IOException("Disk I/O error occurred",
            new UnauthorizedAccessException("Access denied to data directory")));
}
catch (Exception ex)
{
    // Get the complete error message chain
    string fullMessage = ex.GetFullMessage();
    Console.WriteLine($"Full error message: {fullMessage}");
    // Output: Full error message: Database operation failed -> Disk I/O error occurred -> Access denied to data directory

    // Get the complete stack trace including inner exceptions
    string fullStackTrace = ex.GetFullStackTrace();
    Console.WriteLine($"Full stack trace available ({fullStackTrace.Length} characters)");

    // Check if exception is of a specific type
    bool isIOException = ex.Is<IOException>();
    Console.WriteLine($"Is IOException: {isIOException}");
    
    bool isTimeoutException = ex.Is<TimeoutException>();
    Console.WriteLine($"Is TimeoutException: {isTimeoutException}");

    // Find a specific exception type in the chain
    var ioException = ex.FindInnerException<IOException>();
    if (ioException != null)
    {
        Console.WriteLine($"Found IOException: {ioException.Message}");
    }

    // Get a safe user-facing error message
    string userMessage = ex.GetSafeMessage();
    Console.WriteLine($"User message: {userMessage}");
    // Output: User message: The requested operation is not valid in the current state.

    // Get appropriate HTTP status code for the exception
    int statusCode = ex.GetHttpStatusCode();
    Console.WriteLine($"HTTP status code: {statusCode}");
    // Output: HTTP status code: 409 (Conflict for InvalidOperationException)

    // Check if exception is retryable
    bool shouldRetry = ex.IsRetryable();
    Console.WriteLine($"Should retry: {shouldRetry}");
    // Output: Should retry: True (IOException is retryable)

    // Convert exception to error object for API responses
    var errorObject = ex.ToErrorObject();
    Console.WriteLine($"Error object: {errorObject}");
    
    // Get structured log message
    string logMessage = ex.ToLogMessage("DatabaseService");
    Console.WriteLine($"Log message preview: {logMessage.Substring(0, Math.Min(100, logMessage.Length))}...");
}

// Example with HttpRequestException
try
{
    throw new HttpRequestException("Failed to connect to external API", null, HttpStatusCode.ServiceUnavailable);
}
catch (Exception ex)
{
    // These methods work with any exception type
    Console.WriteLine($"Safe message: {ex.GetSafeMessage()}");
    Console.WriteLine($"Status code: {ex.GetHttpStatusCode()}");
    Console.WriteLine($"Is retryable: {ex.IsRetryable()}");
}
```

These extension methods provide a comprehensive toolkit for exception handling, making it easier to implement consistent error handling patterns across your application while maintaining clean separation between technical details and user-facing messages.

### Usage Examples

```csharp
using System;
using System.Linq;
using System.Threading.Tasks;
using DotnetServiceScaffold.Domain.Enums;
using DotnetServiceScaffold.Domain.Models;
using DotnetServiceScaffold.Infrastructure.Data.Repository;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

// Setup dependency injection with DbContext
var services = new ServiceCollection();
services.AddDbContext<ServiceScaffoldDbContext>(options =>
    options.UseSqlite("Data Source=service-scaffold.db"));
services.AddLogging(configure => configure.AddConsole());

var serviceProvider = services.BuildServiceProvider();

// Resolve the service repository
var serviceRepository = new ServiceRepository(
    serviceProvider.GetRequiredService<ServiceScaffoldDbContext>(),
    serviceProvider.GetRequiredService<ILogger<ServiceRepository>>());

var serviceId = Guid.NewGuid();
var ownerId = Guid.NewGuid();

// Get a service by name
var serviceByName = await serviceRepository.GetByNameAsync("user-service");

// Get services by status
var activeServices = await serviceRepository.GetByStatusAsync(ServiceStatus.Healthy);
var unhealthyServices = await serviceRepository.GetByStatusAsync(ServiceStatus.Unhealthy);

// Get all enabled services
var enabledServices = await serviceRepository.GetEnabledServicesAsync();

// Get services by owner
var ownerServices = await serviceRepository.GetByOwnerAsync(ownerId);

// Get a service with its metrics
var serviceWithMetrics = await serviceRepository.GetWithMetricsAsync(serviceId, metricsCount: 20);
if (serviceWithMetrics != null)
{
    Console.WriteLine($"Service {serviceWithMetrics.ServiceName} has {serviceWithMetrics.Metrics.Count} metrics");
}

// Find unhealthy services
var unhealthyServicesList = await serviceRepository.GetUnhealthyServicesAsync();
Console.WriteLine($"Found {unhealthyServicesList.Count()} unhealthy services");

// Find services without recent health checks (threshold: 5 minutes)
var staleServices = await serviceRepository.GetServicesWithoutRecentHealthCheckAsync(minutesThreshold: 5);
Console.WriteLine($"Found {staleServices.Count()} services without recent health checks");

// Create and add a new service
var newService = new ServiceRegistration
{
    Id = serviceId,
    ServiceName = "api-gateway",
    Endpoint = "https://api.example.com/gateway",
    Description = "API Gateway service",
    Status = ServiceStatus.Healthy,
    IsEnabled = true,
    OwnerId = ownerId,
    CreatedAt = DateTime.UtcNow,
    UpdatedAt = DateTime.UtcNow
};

await serviceRepository.AddAsync(newService);
await serviceRepository.SaveChangesAsync();

// Update service status
var existingService = await serviceRepository.GetByNameAsync("api-gateway");
if (existingService != null)
{
    existingService.Status = ServiceStatus.Degraded;
    existingService.UpdatedAt = DateTime.UtcNow;
    await serviceRepository.UpdateAsync(existingService);
}
```

This example demonstrates how to use the `ServiceRepository` for service-specific queries including retrieving services by various criteria, working with health statuses, managing service metrics, and performing CRUD operations on service registrations.

## DockerComposeOptions

The `DockerComposeOptions` class provides configuration for generating Docker Compose files. It controls service naming, port mappings, environment variables, resource limits, and optional infrastructure services like Caddy reverse proxy, Prometheus metrics, and Redis caching. Use this class to customize container deployment configurations for different environments.

### Usage Example

```csharp
using DotnetServiceScaffold.Infrastructure.DockerCompose;

// Create Docker Compose configuration for production deployment
var options = new DockerComposeOptions
{
    ServiceName = "my-api",
    ImageName = "mycompany/api-service:2.1.0",
    HostPort = 80,
    ContainerPort = 5000,
    Environment = "Production",
    ConnectionString = "Data Source=/app/data/production.db",
    
    // Add custom environment variables
    EnvironmentVariables = new Dictionary<string, string>
    {
        ["ASPNETCORE_ENVIRONMENT"] = "Production",
        ["LOG_LEVEL"] = "Information",
        ["ENABLE_METRICS"] = "true"
    },
    
    // Configure volumes for persistent data
    Volumes = new Dictionary<string, string>
    {
        ["api-data"] = "/app/data",
        ["api-logs"] = "/app/logs"
    },
    
    // Enable optional infrastructure services
    IncludeCaddy = true,
    CaddyDomain = "api.example.com",
    IncludePrometheus = true,
    IncludeRedis = true,
    
    // Resource limits
    CpuLimit = "2",
    MemoryLimit = "1G"
};

// The options can be passed to DockerComposeGenerator to create a docker-compose.yml file
// var composeContent = DockerComposeGenerator.Generate(options);
```

This example demonstrates how to configure `DockerComposeOptions` with service details, environment settings, resource constraints, and optional infrastructure components for containerized deployments.

## HealthCheckResult

The `HealthCheckResult` class records the results of health checks performed on services, tracking response times, HTTP status codes, system resource usage, and error conditions. It provides methods to evaluate service health status, response time acceptability, and resource utilization thresholds, enabling comprehensive monitoring and alerting capabilities for service reliability.

### Usage Examples

```csharp
using System;
using DotnetServiceScaffold.Domain.Models;
using DotnetServiceScaffold.Domain.Enums;

// Create a health check result for a successful API service check
var successResult = new HealthCheckResult
{
    Id = Guid.NewGuid(),
    ServiceId = Guid.Parse("550e8400-e29b-41d4-a716-446655440000"),
    Status = HealthStatus.Healthy,
    HttpStatusCode = 200,
    ResponseTimeMs = 125,
    CheckedAt = DateTime.UtcNow,
    CheckMethod = "GET",
    CheckEndpoint = "https://api.example.com/health",
    CpuUsagePercent = 12.5m,
    MemoryUsagePercent = 45.2m,
    DiskUsageBytes = 1024 * 1024 * 512 // 512MB
};

// Evaluate if the service is healthy
bool isHealthy = successResult.IsHealthy();
Console.WriteLine($"Service is healthy: {isHealthy}"); // true

// Check if response time is acceptable (default threshold: 5000ms)
bool isResponseTimeOk = successResult.IsResponseTimeAcceptable();
Console.WriteLine($"Response time acceptable: {isResponseTimeOk}"); // true

// Check if system resources are within acceptable ranges
bool resourcesHealthy = successResult.AreResourcesHealthy();
Console.WriteLine($"Resources healthy: {resourcesHealthy}"); // true

// Get a human-readable summary
string summary = successResult.GetSummary();
Console.WriteLine(summary);
// Output: Status: Healthy | HTTP 200 | Response Time: 125ms | CPU: 12.5% | Memory: 45.2%

// Create a failed health check result for a service experiencing issues
var failedResult = new HealthCheckResult
{
    Id = Guid.NewGuid(),
    ServiceId = Guid.Parse("550e8400-e29b-41d4-a716-446655440000"),
    Status = HealthStatus.Unhealthy,
    HttpStatusCode = 500,
    ResponseTimeMs = 15000,
    ErrorMessage = "Database connection timeout",
    ResponseBody = "{\"error\": \"Database unavailable\"}",
    CheckedAt = DateTime.UtcNow.AddMinutes(-5),
    CheckMethod = "GET",
    CheckEndpoint = "https://api.example.com/health",
    CpuUsagePercent = 98.7m,
    MemoryUsagePercent = 95.4m,
    DiskUsageBytes = 1024L * 1024 * 1024 * 10 // 10GB
};

// Evaluate the failed result
Console.WriteLine($"Service is healthy: {failedResult.IsHealthy()}"); // false
Console.WriteLine($"Response time acceptable: {failedResult.IsResponseTimeAcceptable(thresholdMs: 5000)}"); // false
Console.WriteLine($"Resources healthy: {failedResult.AreResourcesHealthy(cpuThreshold: 90, memoryThreshold: 85)}"); // false

// Get summary for the failed result
string failedSummary = failedResult.GetSummary();
Console.WriteLine(failedSummary);
// Output: Status: Unhealthy | HTTP 500 | Response Time: 15000ms | CPU: 98.7% | Memory: 95.4% | Error: Database connection timeout

// Create a degraded health check result (service responding but with issues)
var degradedResult = new HealthCheckResult
{
    Id = Guid.NewGuid(),
    ServiceId = Guid.Parse("550e8400-e29b-41d4-a716-446655440000"),
    Status = HealthStatus.Degraded,
    HttpStatusCode = 200,
    ResponseTimeMs = 8500,
    CheckedAt = DateTime.UtcNow,
    CheckMethod = "GET",
    CheckEndpoint = "https://api.example.com/health"
};

// Evaluate degraded result
Console.WriteLine($"Service is healthy: {degradedResult.IsHealthy()}"); // false (Status is Degraded)
Console.WriteLine($"Response time acceptable: {degradedResult.IsResponseTimeAcceptable()}"); // false (8500ms > 5000ms)
Console.WriteLine($"Resources healthy: {degradedResult.AreResourcesHealthy()}"); // true (no resource data)

// Access related service information (if loaded)
if (successResult.Service != null)
{
    Console.WriteLine($"Service: {successResult.Service.ServiceName}");
}
```

## HealthCheckRepository

The `HealthCheckRepository` provides data access and analytics for service health check results. It extends the generic `Repository<T>` class to offer specialized methods for querying health check data including retrieving results by service ID, finding recent or failed results, calculating average response times, counting failures, and cleaning up old health check records. The repository is designed for monitoring dashboards, alerting systems, and service reliability analysis.

### Usage Example

```csharp
using System;
using System.Linq;
using System.Threading.Tasks;
using DotnetServiceScaffold.Domain.Models;
using DotnetServiceScaffold.Infrastructure.Data.Repository;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

// Setup dependency injection with DbContext
var services = new ServiceCollection();
services.AddDbContext<ServiceScaffoldDbContext>(options =>
  options.UseSqlite("Data Source=service-scaffold.db"));
services.AddLogging(configure => configure.AddConsole());

var serviceProvider = services.BuildServiceProvider();

// Resolve the health check repository
var healthCheckRepository = new HealthCheckRepository(
  serviceProvider.GetRequiredService<ServiceScaffoldDbContext>(),
  serviceProvider.GetRequiredService<ILogger<HealthCheckRepository>>());

var serviceId = Guid.NewGuid();

// Get all health check results for a service
var allResults = await healthCheckRepository.GetByServiceIdAsync(serviceId);
Console.WriteLine($"Found {allResults.Count()} total health check results");

// Get recent health check results (last 20 checks)
var recentResults = await healthCheckRepository.GetRecentResultsAsync(serviceId, count: 20);
Console.WriteLine($"Found {recentResults.Count()} recent health check results");

// Get the latest health check result
var latestResult = await healthCheckRepository.GetLatestResultAsync(serviceId);
if (latestResult != null)
{
  Console.WriteLine($"Latest result - Healthy: {latestResult.IsHealthy}, Response Time: {latestResult.ResponseTimeMs}ms");
}

// Get failed health check results from the last 24 hours
var failedResults = await healthCheckRepository.GetFailedResultsAsync(serviceId, hoursBack: 24);
Console.WriteLine($"Found {failedResults.Count()} failed health checks in last 24 hours");

// Calculate average response time for the last hour
var avgResponseTime = await healthCheckRepository.GetAverageResponseTimeAsync(serviceId, minutesBack: 60);
Console.WriteLine($"Average response time: {avgResponseTime:F2}ms");

// Count failures in the last hour
var failureCount = await healthCheckRepository.GetFailureCountAsync(serviceId, minutesBack: 60);
Console.WriteLine($"Failure count: {failureCount}");

// Clean up old health check results (older than 30 days)
await healthCheckRepository.DeleteOldResultsAsync(serviceId, daysToKeep: 30);
Console.WriteLine("Old health check results cleanup completed");

// Add a new health check result
var newHealthCheck = new HealthCheckResult
{
  Id = Guid.NewGuid(),
  ServiceId = serviceId,
  IsHealthy = true,
  ResponseTimeMs = 42,
  StatusCode = 200,
  CheckedAt = DateTime.UtcNow,
  Details = "Service responded within acceptable time"
};

await healthCheckRepository.AddAsync(newHealthCheck);
await healthCheckRepository.SaveChangesAsync();
```

This example demonstrates how to use the `HealthCheckRepository` for querying health check data, calculating reliability metrics, and managing health check history for monitoring and alerting purposes.


### Usage Example

```csharp
using DotnetServiceScaffold.Infrastructure.Extensions;
using Microsoft.Extensions.DependencyInjection;

// Setup service collection with all required services
var services = new ServiceCollection();

// Register application services
services.AddApplicationServices();

// Register integration services for external API calls and webhooks
services.AddIntegrationServices();

// Register caching services
services.AddCachingServices();

// Register background services for periodic tasks
services.AddBackgroundServices();

// Register API key authentication and rate limiting
services.AddApiAuthentication();

// Build service provider
var serviceProvider = services.BuildServiceProvider();

// Resolve registered services
var domainEventPublisher = serviceProvider.GetRequiredService<IDomainEventPublisher>();
var cacheService = serviceProvider.GetRequiredService<ICacheService>();
var externalApiClient = serviceProvider.GetRequiredService<IExternalApiClient>();
var httpClientFactory = serviceProvider.GetRequiredService<ICustomHttpClientFactory>();
```

This example demonstrates how to use the `ServiceCollectionExtensions` methods to configure the dependency injection container with all infrastructure and application services needed for a typical ASP.NET Core application.

## HttpUtility

The `HttpUtility` class provides utility methods for common HTTP operations including authentication header creation, query string manipulation, URL building, status code checking, and response parsing. It simplifies working with `HttpClient` and HTTP responses by providing strongly-typed helpers for common patterns like Basic and Bearer authentication, query parameter handling, and status code classification.

### Usage Examples

```csharp
using System;
using System.Collections.Generic;
using DotnetServiceScaffold.Shared.Utilities;

// Create Basic authentication header
string authHeader = HttpUtility.CreateBasicAuthHeader("admin", "secure-password-123");
Console.WriteLine(authHeader);
// Output: Basic YWRtaW46c2VjdXJlLXBhc3N3b3JkLTEyMw==

// Create Bearer token authorization header
string bearerHeader = HttpUtility.CreateBearerAuthHeader("eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9...");
Console.WriteLine(bearerHeader);
// Output: Bearer eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9...

// Parse Basic authentication header
var basicAuth = HttpUtility.ParseBasicAuthHeader(authHeader);
if (basicAuth.HasValue)
{
    Console.WriteLine($"Username: {basicAuth.Value.Username}, Password: {basicAuth.Value.Password}");
    // Output: Username: admin, Password: secure-password-123
}

// Parse Bearer token from header
string? token = HttpUtility.ParseBearerToken(bearerHeader);
Console.WriteLine(token);
// Output: eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9...

// Build query string from parameters
var queryParams = new Dictionary<string, string>
{
    ["page"] = "1",
    ["limit"] = "10",
    ["search"] = "test query"
};
string queryString = HttpUtility.BuildQueryString(queryParams);
Console.WriteLine(queryString);
// Output: page=1&limit=10&search=test+query

// Parse query string back to dictionary
var parsedParams = HttpUtility.ParseQueryString(queryString);
foreach (var param in parsedParams)
{
    Console.WriteLine($"{param.Key}: {param.Value}");
}
// Output:
// page: 1
// limit: 10
// search: test query

// Build URL with path and query parameters
string apiUrl = HttpUtility.BuildUrl(
    "https://api.example.com/v1",
    "users",
    new Dictionary<string, string> { ["page"] = "1", ["limit"] = "10" }
);
Console.WriteLine(apiUrl);
// Output: https://api.example.com/v1/users?page=1&limit=10

// Check status code categories
int statusCode = 404;
Console.WriteLine($"Is success: {HttpUtility.IsSuccessStatusCode(statusCode)}"); // false
Console.WriteLine($"Is client error: {HttpUtility.IsClientErrorStatusCode(statusCode)}"); // true
Console.WriteLine($"Is server error: {HttpUtility.IsServerErrorStatusCode(statusCode)}"); // false
Console.WriteLine($"Is retryable: {HttpUtility.IsRetryableStatusCode(statusCode)}"); // false

// Get retry delay for retryable status codes
int? delayMs = HttpUtility.GetRetryDelayMs(429, attempt: 1);
Console.WriteLine(delayMs); // ~200ms (with jitter)

// Extract media type and charset from Content-Type header
string? contentType = "application/json; charset=utf-8";
Console.WriteLine(HttpUtility.GetMediaType(contentType)); // application/json
Console.WriteLine(HttpUtility.GetCharset(contentType)); // utf-8

// Mask sensitive information in URLs for logging
string sensitiveUrl = "https://api.example.com/login?username=admin&password=secret123&token=xyz";
string maskedUrl = HttpUtility.MaskSensitiveUrl(sensitiveUrl);
Console.WriteLine(maskedUrl);
// Output: https://api.example.com/login?username=admin&password=***MASKED***&token=***MASKED***
```

### Usage Example

```csharp
using System;
using System.Collections.Generic;
using DotnetServiceScaffold.Shared.Utilities;

// Serialize an object to JSON
var user = new { Id = 1, Name = "John Doe", Email = "john@example.com", Roles = new[] { "Admin", "User" } };
string json = JsonUtility.Serialize(user);
Console.WriteLine(json);
// Output: {"Id":1,"Name":"John Doe","Email":"john@example.com","Roles":["Admin","User"]}

// Serialize with pretty printing (indented JSON)
string prettyJson = JsonUtility.SerializePretty(user);
Console.WriteLine(prettyJson);
/* Output:
{
  "Id": 1,
  "Name": "John Doe",
  "Email": "john@example.com",
  "Roles": [
    "Admin",
    "User"
  ]
}
*/

// Deserialize back to a strongly-typed object
var deserializedUser = JsonUtility.Deserialize<Dictionary<string, object>>(json);
Console.WriteLine(deserializedUser["Name"]); // "John Doe"

// Deserialize to dynamic type
dynamic dynamicUser = JsonUtility.DeserializeDynamic(json);
Console.WriteLine(dynamicUser.Name); // "John Doe"
Console.WriteLine(dynamicUser.Roles[0]); // "Admin"

// Extract a property value from JSON
var email = JsonUtility.GetProperty<string>(json, "Email");
Console.WriteLine(email); // "john@example.com"

// Check if a string is valid JSON
bool isValid = JsonUtility.IsValidJson(json);
Console.WriteLine(isValid); // true

// Get the JSON type
string jsonType = JsonUtility.GetJsonType(json);
Console.WriteLine(jsonType); // "Object"

// Merge two JSON strings
string json1 = "{\"Name\":\"John\",\"Age\":30}";
string json2 = "{\"Age\":31,\"City\":\"New York\"}";
string mergedJson = JsonUtility.MergeJson(json1, json2);
Console.WriteLine(mergedJson); // {"Name":"John","Age":31,"City":"New York"}

// Format JSON for better readability
string formattedJson = JsonUtility.FormatJson(json);
Console.WriteLine(formattedJson);
```

## WebhookClient

`WebhookClient` posts JSON payloads to external endpoints with retries and dead-letter replay. When a secret is passed to `DeliverAsync`, `SendWebhookAsync` or `ReplayDeadLetterAsync`, each request carries three headers:

| Header | Value |
|--------|-------|
| `X-Webhook-Id` | Delivery identifier. Reused when a dead letter is replayed, so receivers can de-duplicate. |
| `X-Webhook-Timestamp` | Unix time in whole seconds (UTC) when this attempt was signed. Recomputed on every retry and replay. |
| `X-Signature` | `HMAC-SHA256=<base64>`, where the HMAC-SHA256 key is the secret and the message is `{timestamp}.{webhookId}.{body}` in UTF-8. |

Receivers should verify the signature against the raw request body and reject timestamps outside their tolerance (for example five minutes) to block replay of captured requests:

```csharp
using DotnetServiceScaffold.Infrastructure.Integration;

var body = await new StreamReader(request.Body).ReadToEndAsync();
var headers = request.Headers.ToDictionary(h => h.Key, h => h.Value.ToString());

if (!WebhookSignature.Verify(body, headers, webhookSecret, TimeSpan.FromMinutes(5)))
{
    return Results.Unauthorized();
}
```

`WebhookSignature.Verify` returns `false` when a header is missing or malformed, when the timestamp is outside the tolerance in either direction, or when the signature does not match. It compares signatures in constant time.

**Breaking change:** earlier versions signed only the body, and receivers that check `X-Signature` against the body alone will reject every request. Update them to verify over `{timestamp}.{webhookId}.{body}` and to read `X-Webhook-Timestamp`, or use `WebhookSignature.Verify`.

## ExternalApiClient

The `ExternalApiClient` is a generic HTTP client for calling external APIs. It handles JSON serialization, error responses, and provides a clean interface for common HTTP operations (GET, POST, PUT, DELETE) with built-in logging and validation. The client automatically deserializes responses into the requested type and throws appropriate exceptions for failed requests.

### Usage Example

```csharp
using System;
using System.Threading.Tasks;
using DotnetServiceScaffold.Infrastructure.Integration;

public class ApiService
{
    private readonly IExternalApiClient _apiClient;

    public ApiService(IExternalApiClient apiClient)
    {
        _apiClient = apiClient;
    }

    public async Task<User?> GetUserAsync(Guid userId)
    {
        var url = "https://api.example.com/users/{userId}";
        return await _apiClient.GetAsync<User>(url);
    }

    public async Task<Product> CreateProductAsync(Product product)
    {
        var url = "https://api.example.com/products";
        return await _apiClient.PostAsync<Product>(url, product);
    }

    public async Task<Product> UpdateProductAsync(Guid productId, Product product)
    {
        var url = "https://api.example.com/products/{productId}";
        return await _apiClient.PutAsync<Product>(url, product);
    }

    public async Task<bool> DeleteProductAsync(Guid productId)
    {
        var url = "https://api.example.com/products/{productId}";
        return await _apiClient.DeleteAsync(url);
    }
}

// Example usage
var apiClient = new ExternalApiClient(httpClientFactory, logger);
var user = await apiClient.GetAsync<User>("https://api.example.com/users/123");
var createdProduct = await apiClient.PostAsync<Product>(
    "https://api.example.com/products",
    new { Name = "New Product", Price = 99.99 }
);
var updated = await apiClient.PutAsync<Product>(
    "https://api.example.com/products/456",
    new { Name = "Updated Product", Price = 129.99 }
);
var deleted = await apiClient.DeleteAsync("https://api.example.com/products/789");
```

This example demonstrates how to use the `ExternalApiClient` to perform common CRUD operations against external APIs with proper type safety and error handling.

## ExternalApiClientExtensionsTests

`ExternalApiClientExtensionsTests` is an xUnit test fixture that verifies the retry, validation, serialization, and request-header behavior of the `ExternalApiClientExtensions` methods. It covers successful GET, POST, PUT, and DELETE calls that retry after transient server errors and deserialize the response, as well as failure paths that throw `HttpRequestException` once all retries are exhausted. It also validates argument guards, asserting `ArgumentNullException`, `ArgumentException`, and `ArgumentOutOfRangeException` for null clients, null or empty URLs, null payloads, and invalid retry or timeout values.

### Usage Example

```csharp
using System;
using System.Net.Http;
using System.Threading.Tasks;
using DotnetServiceScaffold.Infrastructure.Integration;
using DotnetServiceScaffold.Tests;

public class ExternalApiClientExtensionsDemo
{
    public async Task DemonstrateAsync(ExternalApiClient client)
    {
        var user = await client.GetWithRetryAsync<User>("https://api.example.com/users/123");
        var created = await client.PostWithRetryAsync<Response>(
            "https://api.example.com/users",
            new { Name = "New User" });
        var updated = await client.PutWithRetryAsync<Response>(
            "https://api.example.com/users/123",
            new { Name = "Updated User" });
        var deleted = await client.DeleteWithRetryAsync("https://api.example.com/users/123");
    }

    private class User
    {
        public int Id { get; set; }
        public string? Name { get; set; }
    }

    private class Response
    {
        public string? Status { get; set; }
    }
}
```

This example demonstrates how the retry-aware extension methods are exercised in the test fixture, showing successful deserialization for GET, POST, and PUT requests and the boolean result returned by DELETE.

## ResponseFormatterFactory

The `ResponseFormatterFactory` creates and manages response formatters for different media types, implementing the Factory pattern to decouple formatter selection from usage. It maintains a registry of available formatters (JSON, CSV) and selects the appropriate formatter based on the requested media type, falling back to JSON for unsupported types. The factory also allows registering custom formatters at runtime.

### Usage Example

```csharp
using System;
using System.Linq;
using DotnetServiceScaffold.Infrastructure.Formatting;
using DotnetServiceScaffold.Infrastructure.Integration;

// Create the factory with built-in formatters
var factory = new ResponseFormatterFactory();

// Get a formatter for a specific media type
var jsonFormatter = factory.GetFormatter("application/json");
var csvFormatter = factory.GetFormatter("text/csv");

// Check if a media type is supported
bool supportsJson = factory.IsMediaTypeSupported("application/json"); // true
bool supportsXml = factory.IsMediaTypeSupported("application/xml"); // false

// Get all supported media types
var supportedTypes = factory.GetSupportedMediaTypes().ToList();
Console.WriteLine(string.Join(", ", supportedTypes));
// Output: application/json, text/csv, application/csv

// Register a custom formatter for XML responses
factory.RegisterFormatter("application/xml", new XmlResponseFormatter());

// Now XML is supported
bool supportsXmlAfterRegistration = factory.IsMediaTypeSupported("application/xml"); // true
```

This example demonstrates creating a formatter factory, retrieving formatters for different media types, checking support for media types, and registering custom formatters.


## ServiceScaffoldDbContext

The `ServiceScaffoldDbContext` class is the Entity Framework Core DbContext for the service scaffold platform. It manages all database entities including users, service registrations, health checks, metrics, events, API keys, audit logs, and service configurations. The context provides methods for database initialization and schema management, and is designed to work with SQLite by default (with WAL journal mode for better write concurrency).

### Usage Example

```csharp
using DotnetServiceScaffold.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

// Configure DbContext with dependency injection
var services = new ServiceCollection();

// Register DbContext with SQLite (or your preferred database provider)
services.AddDbContext<ServiceScaffoldDbContext>(options =>
    options.UseSqlite("Data Source=service-scaffold.db"));

services.AddLogging(configure => configure.AddConsole());

var serviceProvider = services.BuildServiceProvider();

// Resolve the DbContext
var dbContext = serviceProvider.GetRequiredService<ServiceScaffoldDbContext>();

// Access DbSets for all entities
var users = dbContext.Users;
var serviceRegistrations = dbContext.ServiceRegistrations;
var healthChecks = dbContext.HealthCheckResults;
var metrics = dbContext.ServiceMetrics;
var events = dbContext.ServiceEvents;
var apiKeys = dbContext.ApiKeys;
var auditLogs = dbContext.AuditLogs;
var configurations = dbContext.ServiceConfigurations;

// Initialize the database schema (creates tables if they don't exist)
await dbContext.InitializeDatabaseAsync();

// Example: Query for healthy services
var healthyServices = await serviceRegistrations
    .Include(s => s.HealthCheckResults)
    .Where(s => s.HealthCheckResults.Any(h => h.IsHealthy))
    .ToListAsync();

// Example: Add a new service registration
var newService = new ServiceRegistration
{
    ServiceName = "user-service",
    Endpoint = "https://api.example.com/users",
    Description = "User management service",
    IsActive = true,
    CreatedAt = DateTime.UtcNow
};

await serviceRegistrations.AddAsync(newService);
await dbContext.SaveChangesAsync();

// Example: Record a health check result
var healthCheck = new HealthCheckResult
{
    ServiceId = newService.Id,
    IsHealthy = true,
    ResponseTimeMs = 42,
    StatusCode = 200,
    CheckedAt = DateTime.UtcNow,
    Details = "Service responded within acceptable time"
};

await healthChecks.AddAsync(healthCheck);
await dbContext.SaveChangesAsync();

// Example: Query metrics for a specific service
var serviceMetrics = await metrics
    .Where(m => m.ServiceId == newService.Id)
    .OrderByDescending(m => m.RecordedAt)
    .Take(100)
    .ToListAsync();
```

## StructuredLoggingOptions

The `StructuredLoggingOptions` class configures the structured logging pipeline for the application. It controls application identification, enrichment with contextual information, correlation ID handling, and minimum log level filtering. These options are typically bound from the `StructuredLogging` section in `appsettings.json`.


### Usage Example

```csharp
using DotnetServiceScaffold.Infrastructure.Logging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

// Configure options in appsettings.json
// {
//   "StructuredLogging": {
//     "ApplicationName": "MyProductionService",
//     "EnrichWithMachineName": true,
//     "EnrichWithEnvironment": true,
//     "EnableCorrelationId": true,
//     "CorrelationIdHeader": "X-Request-Id",
//     "EnrichWithRequestContext": true,
//     "MinimumLevel": "Debug"
//   }
// }

// Register logging services with the configured options
var services = new ServiceCollection();

services.AddLogging(loggingBuilder =>
{
    loggingBuilder.AddConfiguration(configuration.GetSection("StructuredLogging"));
    loggingBuilder.AddConsole();
    loggingBuilder.AddDebug();
});

// Configure structured logging options
services.Configure<StructuredLoggingOptions>(configuration.GetSection("StructuredLogging"));

var serviceProvider = services.BuildServiceProvider();

// Resolve logger and options
var logger = serviceProvider.GetRequiredService<ILogger<Program>>();
var loggingOptions = serviceProvider.GetRequiredService<IOptions<StructuredLoggingOptions>>().Value;

// Use the configured logging
logger.LogInformation("Application {ApplicationName} started in {EnvironmentName}",
    loggingOptions.ApplicationName,
    Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Development");

// Log with correlation ID (automatically added to HTTP requests if EnableCorrelationId is true)
logger.LogWarning("Request processing failed");
```

This example shows how to configure and use `StructuredLoggingOptions` to customize the logging pipeline with application-specific settings and contextual enrichment.


## ServiceMeshOptions

The `ServiceMeshOptions` class configures the service mesh sidecar proxy integration. It controls connection settings to the sidecar admin API, readiness timeouts, mesh identification, and enables/disables mesh integration. These options are typically bound from the `ServiceMesh` section in `appsettings.json`.

### Usage Example

```csharp
using DotnetServiceScaffold.Infrastructure.ServiceMesh;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

// Configure options in appsettings.json
// {
// "ServiceMesh": {
// "AdminEndpoint": "http://localhost:15000",
// "ReadinessTimeoutSeconds": 5,
// "MeshName": "istio",
// "Enabled": true
// }
// }

// Setup service collection with service mesh integration
var services = new ServiceCollection();

// Register service mesh integration with configuration
services.AddServiceMeshIntegration(configuration);

var serviceProvider = services.BuildServiceProvider();

// Resolve the sidecar proxy service
var sidecarProxy = serviceProvider.GetRequiredService<ISidecarProxyService>();

// Check if service mesh is enabled
bool isEnabled = await sidecarProxy.IsServiceMeshEnabledAsync();

// Configure the web application to use service mesh headers
var builder = WebApplication.CreateBuilder();
builder.Services.AddServiceMeshIntegration(builder.Configuration);

var app = builder.Build();

// Add service mesh header propagation middleware
app.UseServiceMeshHeaders();

// Continue with application configuration...
app.Run();
```

This example demonstrates how to configure and use `ServiceMeshOptions` to integrate with a service mesh sidecar proxy, including registering services, checking mesh availability, and enabling header propagation middleware.


## DotnetServiceScaffoldOptions

The `DotnetServiceScaffoldOptions` class provides the root configuration for the DotnetServiceScaffold application. It binds from the `ApplicationSettings` section in `appsettings.json` and controls core application behaviors including health monitoring intervals, security settings, API behavior, caching, and service registration limits. These options are validated using DataAnnotations and provide sensible defaults for production use.

### Usage Example

```csharp
using DotnetServiceScaffold.Shared.Configuration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

// Configure options in appsettings.json
// {
//   "ApplicationSettings": {
//     "HealthCheckInterval": 60,
//     "HealthCheckTimeout": 10,
//     "MaxConcurrentHealthChecks": 5,
//     "MaintenanceMode": false,
//     "AuditLogRetentionDays": 90,
//     "HealthCheckResultRetentionDays": 30,
//     "MaxFailedLoginAttempts": 5,
//     "AccountLockoutDurationMinutes": 30,
//     "PasswordMinimumLength": 8,
//     "EnableCors": true,
//     "AllowedOrigins": ["https://example.com", "https://api.example.com"],
//     "RateLimitPerMinute": 60,
//     "MaxServiceRegistrations": 100,
//     "MaxResponseSize": 1048576,
//     "EnableDetailedErrors": false,
//     "DefaultPageSize": 50,
//     "MaxPageSize": 200,
//     "CacheDurationSeconds": 300,
//     "EnableRequestLogging": true,
//     "MaxCollectionSize": 1000,
//     "JwtTokenExpirationMinutes": 60,
//     "JwtSecret": "your-very-long-secret-key-here",
//     "DatabaseMigrationStrategy": "Auto"
//   }
// }

// Setup service collection with configuration
var services = new ServiceCollection();

// Configure DotnetServiceScaffold options
services.Configure<DotnetServiceScaffoldOptions>(configuration.GetSection("ApplicationSettings"));

// Register application services
services.AddApplicationServices();

var serviceProvider = services.BuildServiceProvider();

// Resolve the options
var options = serviceProvider.GetRequiredService<IOptions<DotnetServiceScaffoldOptions>>().Value;

// Use the configured options throughout the application
Console.WriteLine($"Health checks run every {options.HealthCheckInterval} seconds");
Console.WriteLine($"Maximum concurrent health checks: {options.MaxConcurrentHealthChecks}");
Console.WriteLine($"CORS enabled: {options.EnableCors}");
Console.WriteLine($"Rate limit: {options.RateLimitPerMinute} requests per minute");
```

## ServiceDiscoveryRecord

The `ServiceDiscoveryRecord` class represents a resolved service instance obtained from a discovery backend. It combines addressing information (host, port, scheme) with health telemetry and registry metadata so that consumers can select and route to live endpoints. This record is typically used by service discovery clients, load balancers, and health monitoring systems to make intelligent routing decisions based on instance availability and health status.

### Usage Examples

```csharp
using System;
using System.Collections.Generic;
using DotnetServiceScaffold.Domain.Models;

// Create a new service discovery record for a user service instance
var userServiceRecord = new ServiceDiscoveryRecord
{
    InstanceId = Guid.NewGuid(),
    ServiceName = "user-service",
    Version = "2.1.0",
    Host = "user-service.internal",
    Port = 8443,
    Scheme = "https",
    Weight = 25,
    Priority = 1,
    HealthStatus = DiscoveryHealthStatus.Passing,
    Source = DiscoverySource.Registry,
    Tags = new List<string> { "v2.1.0", "production", "eu-west-1" },
    Metadata = new Dictionary<string, string>
    {
        ["region"] = "eu-west-1",
        ["capacity"] = "high",
        ["maintenance_window"] = "02:00-03:00"
    },
    RegisteredAt = DateTime.UtcNow,
    LastSeenAt = DateTime.UtcNow,
    DnsTtlSeconds = null,
    ConsecutiveFailures = 0
};

// Build the endpoint URI for this service instance
string endpointUri = userServiceRecord.ToEndpointUri();
Console.WriteLine($"Service endpoint: {endpointUri}");
// Output: Service endpoint: https://user-service.internal:8443

// Check if the service instance is alive and healthy
bool isAlive = userServiceRecord.IsAlive();
Console.WriteLine($"Is service alive: {isAlive}");
// Output: Is service alive: True

// Record a successful health check
userServiceRecord.RecordHealthy();
Console.WriteLine($"Health status after check: {userServiceRecord.HealthStatus}");
// Output: Health status after check: Passing
Console.WriteLine($"Consecutive failures: {userServiceRecord.ConsecutiveFailures}");
// Output: Consecutive failures: 0

// Record a failed health check (would escalate to Critical after 3 failures)
userServiceRecord.RecordUnhealthy();
Console.WriteLine($"Health status after failure: {userServiceRecord.HealthStatus}");
// Output: Health status after failure: Warning
Console.WriteLine($"Consecutive failures: {userServiceRecord.ConsecutiveFailures}");
// Output: Consecutive failures: 1

// Create a DNS-sourced service record
var dnsRecord = new ServiceDiscoveryRecord
{
    InstanceId = Guid.NewGuid(),
    ServiceName = "api-gateway",
    Host = "gateway.api.cluster.local",
    Port = 443,
    Scheme = "https",
    Source = DiscoverySource.Dns,
    DnsTtlSeconds = 30,
    Weight = 50,
    Priority = 0,
    Tags = new List<string> { "v3.2.1", "tls-enabled" },
    Metadata = new Dictionary<string, string> { ["protocol"] = "grpc-web" }
};

// Use the record for load balancing decisions
if (dnsRecord.IsAlive(TimeSpan.FromMinutes(2)))
{
    Console.WriteLine($"Using {dnsRecord.ServiceName} at {dnsRecord.ToEndpointUri()}");
}
```

## ServiceDiscoveryOptions

The `ServiceDiscoveryOptions` class configures service discovery behavior for locating and connecting to other services within a distributed system. It supports multiple discovery modes (DNS-based, registry-based, or hybrid), configurable load balancing strategies, caching policies, and self-registration capabilities. These options are typically bound from the `ServiceDiscovery` section in `appsettings.json`.

### Usage Example

```csharp
using System;
using DotnetServiceScaffold.Infrastructure.ServiceDiscovery;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

// Configure options in appsettings.json
// {
// "ServiceDiscovery": {
// "Enabled": true,
// "Mode": "Hybrid",
// "LoadBalancing": "RoundRobin",
// "CacheTtl": "00:00:30",
// "RefreshInterval": "00:01:00",
// "ResolutionTimeout": "00:00:05",
// "SearchDomain": "cluster.local",
// "PreferSrvRecords": true,
// "DnsServerAddress": "8.8.8.8",
// "DnsServerPort": 53,
// "DefaultPort": 8080,
// "DefaultScheme": "https",
// "MaxRetries": 3,
// "SocketTimeout": "00:00:05",
// "AgentEndpoint": "http://localhost:8500",
// "AclToken": "your-acl-token-here",
// "OnlyHealthyInstances": true
// }
// }

// Setup service collection with service discovery configuration
var services = new ServiceCollection();

services.Configure<ServiceDiscoveryOptions>(options =>
{
    options.Enabled = true;
    options.Mode = DiscoveryMode.Hybrid;
    options.LoadBalancing = LoadBalancingStrategy.RoundRobin;
    options.CacheTtl = TimeSpan.FromSeconds(30);
    options.RefreshInterval = TimeSpan.FromMinutes(1);
    options.ResolutionTimeout = TimeSpan.FromSeconds(5);
    options.SearchDomain = "cluster.local";
    options.PreferSrvRecords = true;
    options.DnsServerAddress = "8.8.8.8";
    options.DnsServerPort = 53;
    options.DefaultPort = 8080;
    options.DefaultScheme = "https";
    options.MaxRetries = 3;
    options.SocketTimeout = TimeSpan.FromSeconds(5);
    options.AgentEndpoint = "http://localhost:8500";
    options.AclToken = "your-acl-token-here";
    options.OnlyHealthyInstances = true;

    // Configure DNS-specific options
    options.Dns.PreferSrvRecords = true;
    options.Dns.SearchDomain = "cluster.local";
    options.Dns.DnsServerAddress = "8.8.8.8";
    options.Dns.DefaultPort = 8080;
    options.Dns.DefaultScheme = "https";

    // Configure Registry-specific options
    options.Registry.ServiceName = "my-service";
    options.Registry.ServiceId = Guid.NewGuid().ToString();
    options.Registry.Ttl = TimeSpan.FromSeconds(30);

    // Configure SelfRegistration options
    options.SelfRegistration.Enabled = true;
    options.SelfRegistration.ServiceName = "user-service";
    options.SelfRegistration.AdvertiseHost = "192.168.1.100";
    options.SelfRegistration.AdvertisePort = 5001;
    options.SelfRegistration.Version = "1.0.0";
});

// Register service discovery components
services.AddServiceDiscovery(configuration);

var serviceProvider = services.BuildServiceProvider();

// Resolve service discovery service
var discoveryService = serviceProvider.GetRequiredService<IServiceDiscoveryService>();

// Discover services using configured options
var result = await discoveryService.DiscoverAsync("product-service");
if (result.IsSuccess && result.Value is { } instances)
{
    Console.WriteLine($"Found {instances.Count} instances");
}
```

This example demonstrates configuring `ServiceDiscoveryOptions` with DNS, registry, and self-registration settings, then using the discovery service to locate service instances based on the configured options.



## DnsServiceDiscoveryProvider

The `DnsServiceDiscoveryProvider` implements service discovery using DNS SRV records with automatic A-record fallback. It sends raw UDP DNS queries to query SRV records (not supported by `System.Net.Dns`) and falls back to standard DNS A-record lookups when SRV records are unavailable or return no results. The provider supports watching for service instance changes and automatically respects DNS TTL values for polling intervals.

### Usage Example

```csharp
using System;
using System.Threading.Tasks;
using DotnetServiceScaffold.Domain.Models;
using DotnetServiceScaffold.Infrastructure.ServiceDiscovery;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

// Setup service collection with DNS service discovery
var services = new ServiceCollection();
services.AddLogging(configure => configure.AddConsole());
services.Configure<ServiceDiscoveryOptions>(options =>
{
    options.Dns.PreferSrvRecords = true;
    options.Dns.SearchDomain = "cluster.local";
    options.Dns.DnsServerAddress = "8.8.8.8";
    options.Dns.DefaultPort = 8080;
    options.Dns.DefaultScheme = "https";
});
services.AddSingleton<IServiceDiscoveryProvider, DnsServiceDiscoveryProvider>();

var serviceProvider = services.BuildServiceProvider();

// Resolve a service by name
var dnsProvider = serviceProvider.GetRequiredService<IServiceDiscoveryProvider>();
var resolutionResult = await dnsProvider.ResolveAsync("user-service");

if (resolutionResult.IsSuccess && resolutionResult.Value is { } records)
{
    Console.WriteLine($"Found {records.Count} instances of user-service:");
    foreach (var record in records)
    {
        var endpointUri = record.ToEndpointUri();
        Console.WriteLine($"  - {endpointUri} (Weight: {record.Weight}, Priority: {record.Priority})");
    }
}

// Watch for service instance changes (polls based on DNS TTL)
await foreach (var currentRecords in dnsProvider.WatchAsync("product-service"))
{
    Console.WriteLine($"Service instances updated: {currentRecords.Count} instances");
    foreach (var record in currentRecords)
    {
        Console.WriteLine($"  - {record.Host}:{record.Port}");
    }
}

// Check if DNS provider is available
bool isAvailable = await dnsProvider.IsAvailableAsync();
Console.WriteLine($"DNS provider available: {isAvailable}");
```

This example demonstrates configuring the DNS service discovery provider, resolving service instances by name, watching for changes, and checking provider availability. The provider automatically handles SRV record lookups with A-record fallback and respects DNS TTL values for polling intervals.


## MetricsService

The `MetricsService` provides in-process metrics collection for tracking application performance counters, gauges, and timing data. It's designed for lightweight, low-overhead metric collection within a single process and can be used to monitor application health, track request rates, measure operation durations, and expose metrics for debugging purposes. For production monitoring, integrate with Prometheus, Application Insights, or similar monitoring systems.

### Usage Example

```csharp
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using DotnetServiceScaffold.Infrastructure.Metrics;
using Microsoft.Extensions.Logging;

// Create metrics service with logger
var loggerFactory = LoggerFactory.Create(builder => builder.AddConsole());
var metricsService = new MetricsService(loggerFactory.CreateLogger<MetricsService>());

// Track request counts with different endpoints
metricsService.IncrementCounter("api.requests.total");
metricsService.IncrementCounter("api.requests.total", 1, new Dictionary<string, string> { { "endpoint", "/users" } });
metricsService.IncrementCounter("api.requests.total", 1, new Dictionary<string, string> { { "endpoint", "/products" } });

// Track current memory usage as a gauge
metricsService.RecordGauge("system.memory.used_mb", 1024.5);
metricsService.RecordGauge("system.memory.used_mb", 1536.2, new Dictionary<string, string> { { "process", "worker" } });

// Measure operation duration
var result = await metricsService.MeasureAsync("api.database.query.duration_ms", async () =>
{
    await Task.Delay(150); // Simulate database query
    return "query completed";
});

// Record timing directly
metricsService.RecordTiming("api.external_api.response_time_ms", 250, new Dictionary<string, string> { { "api", "payment" } });

// Get all metrics for inspection or export
var allMetrics = await metricsService.GetMetricsAsync();

// Reset metrics when needed (e.g., during application restart)
await metricsService.ResetAsync();

// Example: Monitor HTTP request handling
public class MetricsMiddleware
{
    private readonly RequestDelegate _next;
    private readonly MetricsService _metrics;

    public MetricsMiddleware(RequestDelegate next, MetricsService metrics)
    {
        _next = next;
        _metrics = metrics;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            await _next(context);
        }
        finally
        {
            sw.Stop();
            _metrics.RecordTiming("http.request.duration_ms", sw.ElapsedMilliseconds,
                new Dictionary<string, string>
                {
                    { "method", context.Request.Method },
                    { "path", context.Request.Path },
                    { "status", context.Response.StatusCode.ToString() }
                });
            _metrics.IncrementCounter("http.requests.total");
        }
    }
}
```

This example demonstrates how to use `MetricsService` to track application performance metrics including counters for request counts, gauges for system resources, and timers for operation durations. The service supports tagging metrics with dimensions for detailed analysis and provides methods to retrieve and reset collected metrics.

## ISidecarProxyService

The `ISidecarProxyService` interface provides a contract for interacting with local sidecar proxy admin APIs compatible with Envoy (such as those injected by Istio, Consul Connect, or Linkerd). It exposes methods for checking proxy readiness, retrieving cluster information, managing connection draining during shutdown, and detecting whether the application is running inside a service mesh environment.

### Usage Example

```csharp
using System;
using System.Threading.Tasks;
using DotnetServiceScaffold.Infrastructure.ServiceMesh;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

public class ServiceMeshHealthReporter
{
    private readonly ISidecarProxyService _sidecarProxy;
    private readonly ILogger<ServiceMeshHealthReporter> _logger;

    public ServiceMeshHealthReporter(
        ISidecarProxyService sidecarProxy,
        ILogger<ServiceMeshHealthReporter> logger)
    {
        _sidecarProxy = sidecarProxy;
        _logger = logger;
    }

    public async Task ReportMeshStatusAsync()
    {
        // Check if service mesh integration is enabled and ready
        bool isEnabled = await _sidecarProxy.IsServiceMeshEnabledAsync();
        
        if (!isEnabled)
        {
            _logger.LogInformation("Service mesh integration is disabled or not available");
            return;
        }

        // Get detailed proxy information
        var proxyInfo = await _sidecarProxy.GetProxyInfoAsync();
        
        _logger.LogInformation("Sidecar Proxy Status:");
        _logger.LogInformation("- Version: {Version}", proxyInfo.ProxyVersion);
        _logger.LogInformation("- Status: {Status}", proxyInfo.Status);
        _logger.LogInformation("- Mesh: {MeshName}", proxyInfo.MeshName);
        _logger.LogInformation("- Clusters: {ClusterCount}", proxyInfo.UpstreamClusters.Count);

        // Check readiness status
        bool isReady = await _sidecarProxy.CheckReadinessAsync();
        _logger.LogInformation("Proxy readiness: {IsReady}", isReady);

        // Get upstream clusters information
        var clusters = await _sidecarProxy.GetUpstreamClustersAsync();
        
        foreach (var cluster in clusters)
        {
            _logger.LogInformation(
                "Cluster: {Name} - Healthy: {Healthy}/{Total} hosts",
                cluster.Name,
                cluster.HealthyHosts,
                cluster.TotalHosts);
        }
    }

    public async Task PrepareForShutdownAsync()
    {
        // Gracefully drain connections before application shutdown
        await _sidecarProxy.DrainConnectionsAsync(drainSeconds: 15);
        _logger.LogInformation("Application shutdown sequence initiated with connection draining");
    }
}

// Example usage in DI setup
var services = new ServiceCollection();
services.AddLogging(configure => configure.AddConsole());
services.AddSidecarProxyIntegration(); // Registers ISidecarProxyService

var serviceProvider = services.BuildServiceProvider();

var reporter = serviceProvider.GetRequiredService<ServiceMeshHealthReporter>();
await reporter.ReportMeshStatusAsync();

// During graceful shutdown
// await reporter.PrepareForShutdownAsync();
```

This example demonstrates how to use `ISidecarProxyService` to integrate with a service mesh sidecar proxy for health reporting, readiness checks, cluster monitoring, and graceful shutdown procedures.



## ResilientHttpMessageHandler

`ResilientHttpMessageHandler` protects outbound HTTP calls made by the registered `external-api`, `IExternalReadClient`, and `IExternalWriteClient` clients. `AddIntegrationServices()` registers the handler, binds the `Resilience` configuration section, and validates the settings when the application starts.

### Retry and timeout behavior

- The handler makes one initial attempt plus as many retries as `RetryCount` allows. Setting `RetryCount` to `0` disables retries.
- HTTP 408, HTTP 429, all 5xx responses, `HttpRequestException`, and per-attempt timeouts are transient failures. Other HTTP responses are returned immediately and reset the circuit breaker's consecutive-failure count.
- Each retry waits for a random duration from zero up to `min(BaseDelayMilliseconds * 2^(attempt - 1), MaxDelayMilliseconds)`. This full jitter helps prevent multiple clients from retrying at the same time.
- `PerAttemptTimeoutSeconds` applies separately to each attempt. Caller cancellation is propagated and does not become a retryable timeout.
- If every attempt returns a transient HTTP response, the final response is returned to the caller. If every attempt ends with an exception or timeout, the handler throws `HttpRequestException` with the last failure as its inner exception.
- The request is cloned for every attempt, including buffered content, headers, and request options, so it can be sent again safely.

Each transient attempt is also recorded as a circuit-breaker failure. Once the consecutive-failure threshold is reached, the circuit opens; subsequent attempts fail immediately with `BrokenCircuitException`. After the configured break duration, the first request transitions the circuit to half-open and requests are permitted again. A successful attempt closes the circuit and resets its failure count, while a failed half-open attempt opens it again for another break period. The circuit state is shared by the clients that use this handler registration, so failures through one of those clients can short-circuit the others.

### Configuration options

Configure the policy in the `Resilience` section of application configuration:

```json
{
  "Resilience": {
    "RetryCount": 3,
    "BaseDelayMilliseconds": 200,
    "MaxDelayMilliseconds": 30000,
    "PerAttemptTimeoutSeconds": 10,
    "CircuitBreakerFailureThreshold": 5,
    "CircuitBreakerBreakDurationSeconds": 30
  }
}
```

| Option | Default | Valid values | Purpose |
| --- | ---: | --- | --- |
| `RetryCount` | `3` | `0`-`10` | Maximum retries after the initial attempt. |
| `BaseDelayMilliseconds` | `200` | `1`-`60000` | Starting value for exponential backoff. |
| `MaxDelayMilliseconds` | `30000` | `1`-`300000`, and at least `BaseDelayMilliseconds` | Caps the randomized retry delay. |
| `PerAttemptTimeoutSeconds` | `10` | `1`-`300` | Timeout for each individual attempt. |
| `CircuitBreakerFailureThreshold` | `5` | `1`-`100` | Consecutive transient attempts that open the circuit. |
| `CircuitBreakerBreakDurationSeconds` | `30` | `1`-`3600` | Time the circuit remains open before a probe is allowed. |

The handler reads retry, delay, and timeout options through `IOptionsMonitor` at the start of every request, so supported configuration reloads affect new requests. The circuit breaker's threshold and break duration are captured when its singleton state is created; restart the application to apply changes to those two settings.

## HttpClientFactory

The `HttpClientFactory` provides a centralized way to create configured `HttpClient` instances with standardized settings for timeouts, headers, and authentication. It wraps the default `IHttpClientFactory` from .NET's dependency injection system and adds convenience methods for common HTTP client configurations including authenticated clients with API keys, Bearer tokens, and custom base URLs.

## JsonResponseFormatter

The `JsonResponseFormatter` formats objects as JSON responses with consistent formatting, null handling, and date serialization. It uses camelCase property naming, ignores null values by default, and serializes dates in ISO 8601 UTC format. The formatter supports all JSON-based media types and provides custom date serialization through a dedicated converter.

### Usage Example

```csharp
using System;
using System.Text.Json;
using DotnetServiceScaffold.Infrastructure.Formatting;

// Create the JSON formatter with default options
var formatter = new JsonResponseFormatter();

// Check if the formatter can handle a media type
bool canFormatJson = formatter.CanFormat("application/json");
bool canFormatJsonCustom = formatter.CanFormat("application/json+custom");

// Format a simple object to JSON
var user = new { Id = 1, Name = "John Doe", Email = "john@example.com" };
string json = await formatter.FormatAsync(user);
Console.WriteLine(json);
// Output: {"id":1,"name":"John Doe","email":"john@example.com"}

// Format a null value
string nullJson = await formatter.FormatAsync(null);
Console.WriteLine(nullJson); // null

// Format an object with DateTime
var order = new { 
    Id = 101, 
    CreatedAt = DateTime.UtcNow,
    Status = "Processing"
};
string orderJson = await formatter.FormatAsync(order);
Console.WriteLine(orderJson);
// Output: {"id":101,"createdAt":"2024-07-15T14:30:45.1234567Z","status":"Processing"}

// Check media type support
bool supportsJson = formatter.CanFormat("application/json");
bool supportsXml = formatter.CanFormat("application/xml");
```

### Usage Example

```csharp
using System;
using System.Net.Http;
using System.Threading.Tasks;
using DotnetServiceScaffold.Infrastructure.Integration;
using Microsoft.Extensions.DependencyInjection;

// Setup in DI container
var services = new ServiceCollection();
services.AddHttpClient();
services.AddSingleton<ICustomHttpClientFactory, HttpClientFactory>();
var serviceProvider = services.BuildServiceProvider();

var factory = serviceProvider.GetRequiredService<ICustomHttpClientFactory>();

// Create a basic HTTP client with default configuration
var defaultClient = factory.CreateClient();

// Create an authenticated client with API key
var apiKeyClient = factory.CreateAuthenticatedClient("your-api-key-here");

// Create a Bearer token authenticated client
var bearerClient = factory.CreateBearerClient("your-bearer-token-here");

// Create a client with custom base URL
var customBaseClient = factory.CreateClientWithBaseUrl("https://api.example.com/v1");

// Use the clients for HTTP requests
var response = await defaultClient.GetAsync("/users/123");
var authResponse = await apiKeyClient.GetAsync("/products");
var bearerResponse = await bearerClient.PostAsync("/orders", new StringContent("{}"));
```

This example shows how to configure and use the `HttpClientFactory` to create different types of HTTP clients for various integration scenarios.

## StringBenchmarks

The `StringBenchmarks` class provides performance benchmarks for common string manipulation operations used throughout the application. It measures the execution time of case conversion, slug generation, sensitive data masking, and random string generation utilities that run on every request.

### Usage Example

```csharp
using DotnetServiceScaffold.Benchmarks;

var benchmarks = new StringBenchmarks();

// Convert camelCase to snake_case
string snakeCase = benchmarks.ToSnakeCase();
Console.WriteLine(snakeCase); // "user_account_service_manager"

// Convert PascalCase to snake_case
string pascalSnake = benchmarks.ToSnakeCasePascal();
Console.WriteLine(pascalSnake); // "user_account_service_manager"

// Convert snake_case to camelCase
string camelCase = benchmarks.ToCamelCase();
Console.WriteLine(camelCase); // "userAccountServiceManager"

// Mask sensitive data (keeps last 4 characters visible)
string maskedKey = benchmarks.MaskSensitive();
Console.WriteLine(maskedKey); // "***************beef"

// Generate random strings of different lengths
string random32 = benchmarks.GenerateRandomString32();
string random64 = benchmarks.GenerateRandomString64();
Console.WriteLine($"Random 32: {random32}");
Console.WriteLine($"Random 64: {random64}");


## RegistryServiceDiscoveryProvider

The `RegistryServiceDiscoveryProvider` facilitates interaction with a service discovery registry, enabling dynamic service registration, lookup, and health monitoring. It provides mechanisms to register and deregister service instances, resolve service endpoints by name, and watch for changes in service configurations.

### Usage Example

```csharp
using System;
using System.Threading.Tasks;
using DotnetServiceScaffold.Domain.Models;
using DotnetServiceScaffold.Infrastructure.ServiceDiscovery;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

// Assume dependencies (httpFactory, options, logger) are injected via DI
var provider = new RegistryServiceDiscoveryProvider(httpFactory, options, logger);

// Registering a service
var registration = new ServiceDiscoveryRecord { Name = "my-service", Address = "10.0.0.1", Port = 8080 };
var registerResult = await provider.RegisterAsync(registration);
if (registerResult.IsSuccess)
{
    Console.WriteLine("Service registered successfully.");
}

// Resolving a service by name
var servicesResult = await provider.ResolveAsync("my-service");
if (servicesResult.IsSuccess)
{
    foreach (var service in servicesResult.Value)
    {
        Console.WriteLine($"Service: {service.Name} at {service.Address}:{service.Port}");
    }
}

// Watching for service changes
await foreach (var serviceList in provider.WatchAsync())
{
    Console.WriteLine($"Received update with {serviceList.Count} services.");
}

// Deregistering a service
var deregisterResult = await provider.DeregisterAsync(registration);
```

## ServiceDiscoveryService

The `ServiceDiscoveryService` orchestrates service discovery operations across DNS-based and registry-based providers with caching, configurable load balancing, and self-registration lifecycle management. It provides methods to discover services, select healthy endpoints, register and deregister service instances, retrieve service statistics, and manage discovery cache.

## AuditLogRepository

The `AuditLogRepository` provides data access methods for audit logging functionality, enabling compliance tracking, security auditing, and operational monitoring. It supports querying audit logs by user, entity, time range, and status, as well as automated cleanup of old logs. This repository is typically used by application services to record and retrieve audit events for security investigations and compliance reporting.

### Usage Example

```csharp
using System;
using System.Linq;
using System.Threading.Tasks;
using DotnetServiceScaffold.Domain.Models;
using DotnetServiceScaffold.Infrastructure.Data.Repository;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

// Setup dependency injection
var services = new ServiceCollection();
services.AddDbContext<ServiceScaffoldDbContext>(options =>
    options.UseSqlite("Data Source=service-scaffold.db"));
services.AddLogging(configure => configure.AddConsole());

var serviceProvider = services.BuildServiceProvider();

// Resolve the audit log repository
var auditLogRepository = serviceProvider.GetRequiredService<AuditLogRepository>();

// Record an audit event (typically done automatically by domain events or application services)
var auditEvent = new AuditLog
{
    UserId = Guid.Parse("123e4567-e89b-12d3-a456-426614174000"),
    EntityType = "User",
    EntityId = Guid.Parse("123e4567-e89b-12d3-a456-426614174000"),
    Action = "Update",
    Status = "Success",
    Changes = "{\"Name\":\"Old Name\",\"Name\":\"New Name\"}",
    Metadata = "{\"ipAddress\":\"192.168.1.100\",\"userAgent\":\"Mozilla/5.0...\"}",
    CreatedAt = DateTime.UtcNow
};

// In a real application, this would be added via DbContext
// await dbContext.AuditLogs.AddAsync(auditEvent);
// await dbContext.SaveChangesAsync();

// Query audit logs by user ID
var userLogs = await auditLogRepository.GetByUserIdAsync(
    Guid.Parse("123e4567-e89b-12d3-a456-426614174000"),
    count: 20
);

Console.WriteLine($"Found {userLogs.Count()} recent logs for user");

// Query audit logs by entity type and ID
var entityLogs = await auditLogRepository.GetByEntityAsync(
    "User",
    Guid.Parse("123e4567-e89b-12d3-a456-426614174000")
);

Console.WriteLine($"Found {entityLogs.Count()} logs for this entity");

// Get recent audit logs for monitoring dashboard
var recentLogs = await auditLogRepository.GetRecentLogsAsync(count: 100);

// Find failed actions for error analysis
var failedActions = await auditLogRepository.GetFailedActionsAsync(count: 50);

Console.WriteLine($"Found {failedActions.Count()} failed actions in last 50 logs");

// Clean up old logs (typically run as a background job)
await auditLogRepository.DeleteOldLogsAsync(daysToKeep: 90);

Console.WriteLine("Old logs cleanup completed");
```

### Usage Example

```csharp
using System;
using System.Threading.Tasks;
using DotnetServiceScaffold.Domain.Models;
using DotnetServiceScaffold.Infrastructure.ServiceDiscovery;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// Setup service collection with service discovery
var services = new ServiceCollection();
services.AddLogging(configure => configure.AddConsole());

// Configure service discovery options
services.Configure<ServiceDiscoveryOptions>(options =>
{
    options.Enabled = true;
    options.Mode = DiscoveryMode.Hybrid;
    options.LoadBalancing = LoadBalancingStrategy.RoundRobin;
    options.CacheTtl = TimeSpan.FromSeconds(30);
    options.ResolutionTimeout = TimeSpan.FromSeconds(5);
    
    options.SelfRegistration.Enabled = true;
    options.SelfRegistration.ServiceName = "user-service";
    options.SelfRegistration.AdvertiseHost = "192.168.1.100";
    options.SelfRegistration.AdvertisePort = 5001;
    options.SelfRegistration.Version = "1.0.0";
});

// Register service discovery components
services.AddServiceDiscovery(configuration);

var serviceProvider = services.BuildServiceProvider();

// Resolve the service discovery service
var discoveryService = serviceProvider.GetRequiredService<IServiceDiscoveryService>();

// Discover all instances of a service
var discoverResult = await discoveryService.DiscoverAsync("product-service");
if (discoverResult.IsSuccess && discoverResult.Value is { } instances)
{
    Console.WriteLine($"Found {instances.Count} instances of product-service:");
    foreach (var instance in instances)
    {
        Console.WriteLine($" - {instance.ToEndpointUri()} (Weight: {instance.Weight}, Priority: {instance.Priority}, Status: {instance.HealthStatus})");
    }
}

// Select a healthy endpoint using configured load balancing strategy
var endpointResult = await discoveryService.SelectEndpointAsync("payment-service");
if (endpointResult.IsSuccess && endpointResult.Value is { } selectedEndpoint)
{
    Console.WriteLine($"Selected endpoint: {selectedEndpoint.ToEndpointUri()}");
    
    // Use the endpoint for HTTP requests
    var httpClientFactory = serviceProvider.GetRequiredService<ICustomHttpClientFactory>();
    var client = httpClientFactory.CreateClientWithBaseUrl(selectedEndpoint.ToEndpointUri().ToString());
    var response = await client.GetAsync("/api/health");
}

// Register this service instance with the discovery backend
var registerResult = await discoveryService.RegisterSelfAsync();
if (registerResult.IsSuccess)
{
    Console.WriteLine("Service successfully registered with discovery backend.");
}

// Get statistics for a service
var statsResult = await discoveryService.GetServiceStatsAsync("user-service");
if (statsResult.IsSuccess && statsResult.Value is { } stats)
{
    Console.WriteLine($"Service stats for {stats.ServiceName}:");
    Console.WriteLine($" - Total instances: {stats.TotalInstances}");
    Console.WriteLine($" - Healthy: {stats.HealthyInstances}");
    Console.WriteLine($" - Degraded: {stats.DegradedInstances}");
    Console.WriteLine($" - Critical: {stats.CriticalInstances}");
    Console.WriteLine($" - Active source: {stats.ActiveSource}");
}

// Get list of all registered services (requires Registry or Hybrid mode)
var servicesResult = await discoveryService.GetRegisteredServicesAsync();
if (servicesResult.IsSuccess && servicesResult.Value is { } serviceNames)
{
    Console.WriteLine("Registered services:");
    foreach (var serviceName in serviceNames)
    {
        Console.WriteLine($" - {serviceName}");
    }
}

// Refresh cache for a specific service
await discoveryService.RefreshAsync("user-service");

// In ASP.NET Core application setup
var builder = WebApplication.CreateBuilder();
builder.Services.AddServiceDiscovery(builder.Configuration);

var app = builder.Build();
app.UseServiceDiscovery(); // Handles self-registration on startup and deregistration on shutdown

app.Run();
```

## ConfigurationRepositoryTests

The `ConfigurationRepositoryTests` class provides comprehensive integration tests for the `ConfigurationRepository` class, verifying all CRUD operations against a real database using Entity Framework Core. It tests adding, retrieving, updating, and deleting service configuration entries, ensuring the repository correctly persists and retrieves configuration data with proper error handling for non-existent entries.

### Usage Examples

```csharp
using System;
using System.Linq;
using System.Threading.Tasks;
using DotnetServiceScaffold.Domain.Models;
using DotnetServiceScaffold.Infrastructure.Data.Repository;
using Microsoft.EntityFrameworkCore;

// Initialize the configuration repository with your DbContext
var options = new DbContextOptionsBuilder<ApplicationDbContext>()
    .UseSqlite("Data Source=:memory:")
    .Options;

var dbContext = new ApplicationDbContext(options);
var configurationRepository = new ConfigurationRepository(dbContext);

// Add a new configuration entry
var newConfig = new ServiceConfiguration
{
    Id = Guid.NewGuid(),
    Key = "API_TIMEOUT_SECONDS",
    Value = "30",
    ConfigType = "integer",
    Description = "API timeout configuration",
    IsSystemConfig = true,
    CreatedAt = DateTime.UtcNow,
    UpdatedAt = DateTime.UtcNow
};

await configurationRepository.AddAsync(newConfig);
Console.WriteLine("Configuration added successfully");

// Get configuration by ID
var retrievedConfig = await configurationRepository.GetByIdAsync(newConfig.Id);
if (retrievedConfig != null)
{
    Console.WriteLine($"Retrieved configuration: {retrievedConfig.Key} = {retrievedConfig.Value}");
}

// Get configuration by key
var configByKey = await configurationRepository.GetByKeyAsync("API_TIMEOUT_SECONDS");
if (configByKey != null)
{
    Console.WriteLine($"Found configuration by key: {configByKey.Key} = {configByKey.Value}");
}

// Update configuration
if (retrievedConfig != null)
{
    retrievedConfig.Value = "60";
    retrievedConfig.UpdatedAt = DateTime.UtcNow;
    await configurationRepository.UpdateAsync(retrievedConfig);
    Console.WriteLine("Configuration updated successfully");
}

// Delete configuration
await configurationRepository.DeleteAsync(newConfig.Id);
Console.WriteLine("Configuration deleted successfully");

// Verify deletion - should return null
var deletedConfig = await configurationRepository.GetByIdAsync(newConfig.Id);
Console.WriteLine($"Configuration exists after deletion: {deletedConfig != null}");
```

## UserServiceTests

The `UserServiceTests` class provides comprehensive unit tests for the `UserService` class, validating all public members and edge cases. These tests cover user retrieval by ID, user creation with validation, user updates, and user deletion scenarios, ensuring the service handles both success and failure cases correctly.

### Usage Examples

```csharp
using System;
using System.Threading.Tasks;
using DotnetServiceScaffold.Application.Services;
using DotnetServiceScaffold.Domain.Models;
using NSubstitute;

// Initialize the user service with mocked dependencies
var userRepository = Substitute.For<IUserRepository>();
var userService = new UserService(userRepository);

// Test GetUserByIdAsync with existing user
var existingUserId = Guid.NewGuid();
var existingUser = new User { Id = existingUserId, Username = "testuser", Email = "test@example.com" };
userRepository.GetUserByIdAsync(existingUserId).Returns(existingUser);

var retrievedUser = await userService.GetUserByIdAsync(existingUserId);
Console.WriteLine(retrievedUser?.Username); // "testuser"

// Test GetUserByIdAsync with non-existent user
var nonExistentId = Guid.NewGuid();
userRepository.GetUserByIdAsync(nonExistentId).Returns((User)null);

var nullUser = await userService.GetUserByIdAsync(nonExistentId);
Console.WriteLine(nullUser); // null

// Test CreateUserAsync with new user
var newUser = new User { Username = "newuser", Email = "new@example.com" };
userRepository.GetUserByUsernameAsync(newUser.Username).Returns((User)null);

var createdUser = await userService.CreateUserAsync(newUser);
Console.WriteLine(createdUser?.Username); // "newuser"

// Test CreateUserAsync with duplicate username (should throw exception)
var duplicateUser = new User { Username = "existinguser", Email = "existing@example.com" };
userRepository.GetUserByUsernameAsync(duplicateUser.Username).Returns(duplicateUser);

try
{
    await userService.CreateUserAsync(duplicateUser);
    Console.WriteLine("Exception should have been thrown");
}
catch (ServiceScaffoldException ex)
{
    Console.WriteLine(ex.Message); // "Username 'existinguser' is already taken."
}

// Test UpdateUserAsync with existing user
var updateUser = new User { Id = existingUserId, Username = "updateduser", Email = "updated@example.com" };
userRepository.GetUserByIdAsync(existingUserId).Returns(existingUser);

await userService.UpdateUserAsync(updateUser);
Console.WriteLine("User updated successfully");

// Test UpdateUserAsync with non-existent user (should throw exception)
var nonExistentUser = new User { Id = Guid.NewGuid(), Username = "nonexistent", Email = "none@example.com" };
userRepository.GetUserByIdAsync(nonExistentUser.Id).Returns((User)null);

try
{
    await userService.UpdateUserAsync(nonExistentUser);
    Console.WriteLine("Exception should have been thrown");
}
catch (ServiceScaffoldException ex)
{
    Console.WriteLine(ex.Message); // "User with ID '[guid]' not found."
}

// Test DeleteUserAsync with existing user
userRepository.GetUserByIdAsync(existingUserId).Returns(existingUser);

await userService.DeleteUserAsync(existingUserId);
Console.WriteLine("User deleted successfully");

## NotificationServiceTests

The `NotificationServiceTests` class provides comprehensive unit tests for the `NotificationService` class, validating all public members and edge cases. These tests cover individual notifications, bulk communications, emails, and critical alerts, ensuring the notification service handles various scenarios correctly.

### Usage Examples

```csharp
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using DotnetServiceScaffold.Application.Services;
using DotnetServiceScaffold.Domain.Enums;
using FluentAssertions;
using NSubstitute;
using Xunit;

// Initialize the notification service with a mock logger
var logger = Substitute.For<ILogger<NotificationService>>();
var notificationService = new NotificationService(logger);

// Test sending a single notification to a user
[Fact]
public async Task SendNotificationAsync_ShouldReturnTrue_OnSuccess()
{
    // Arrange
    var userId = Guid.NewGuid();
    var subject = "Test Subject";
    var message = "Test Message";

    // Act
    var result = await notificationService.SendNotificationAsync(userId, subject, message);

    // Assert
    result.Should().BeTrue();
}

// Test sending a single notification with a specific type
[Fact]
public async Task SendNotificationAsync_ShouldReturnTrue_OnSuccessWithDifferentType()
{
    // Arrange
    var userId = Guid.NewGuid();
    var subject = "Test Subject";
    var message = "Test Message";

    // Act
    var result = await notificationService.SendNotificationAsync(userId, subject, message, NotificationType.Sms);

    // Assert
    result.Should().BeTrue();
}

// Test sending an email directly to an email address
[Fact]
public async Task SendEmailAsync_ShouldReturnTrue_OnSuccess()
{
    // Arrange
    var email = "test@example.com";
    var subject = "Email Subject";
    var body = "<html><body><h1>Hello</h1></body></html>";

    // Act
    var result = await notificationService.SendEmailAsync(email, subject, body);

    // Assert
    result.Should().BeTrue();
}

// Test sending bulk notifications to multiple users
[Fact]
public async Task SendBulkNotificationAsync_ShouldReturnCorrectCount()
{
    // Arrange
    var userIds = new List<Guid> { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
    var subject = "Bulk Subject";
    var message = "Bulk Message";

    // Act
    var result = await notificationService.SendBulkNotificationAsync(userIds, subject, message);

    // Assert
    result.Should().Be(userIds.Count);
}

// Test handling empty user list in bulk notifications
[Fact]
public async Task SendBulkNotificationAsync_ShouldHandleEmptyUserList()
{
    // Arrange
    var userIds = new List<Guid>();
    var subject = "Empty List";
    var message = "No users";

    // Act
    var result = await notificationService.SendBulkNotificationAsync(userIds, subject, message);

    // Assert
    result.Should().Be(0);
}

// Test sending a critical alert
[Fact]
public async Task SendAlertAsync_ShouldReturnTrue_OnSuccess()
{
    // Arrange
    var alertType = "Critical Error";
    var description = "Database connection lost";
    var details = "Detailed stack trace here";

    // Act
    var result = await notificationService.SendAlertAsync(alertType, description, details);

    // Assert
    result.Should().BeTrue();
}

// Test sending an alert without details
[Fact]
public async Task SendAlertAsync_ShouldReturnTrue_WithoutDetails()
{
    // Arrange
    var alertType = "Warning";
    var description = "High CPU usage";

    // Act
    var result = await notificationService.SendAlertAsync(alertType, description);

    // Assert
    result.Should().BeTrue();
}

## EncryptionUtilityJsonExtensions

The `EncryptionUtilityJsonExtensions` class provides JSON serialization extensions for encryption utility results. Enables serialization and deserialization of encryption operations results to/from JSON.

### Usage Example

```csharp
using System.Text.Json;
using System.Text.Json.Serialization;

// Serialize a string to a JSON string
var json = EncryptionUtilityJsonExtensions.ToJson("Hello, World!");
Console.WriteLine(json);

// Deserialize a JSON string to a string
var original = EncryptionUtilityJsonExtensions.FromJson(json);
Console.WriteLine(original);

// Serialize a byte array to a JSON string
var bytes = System.Text.Encoding.UTF8.GetBytes("Hello, World!");
json = EncryptionUtilityJsonExtensions.ToJson(bytes);
Console.WriteLine(json);

// Deserialize a JSON string to a byte array
var deserialized = EncryptionUtilityJsonExtensions.FromJsonToByteArray(json);
Console.WriteLine(deserialized);

## PerformanceUtilityValidation

The `PerformanceUtilityValidation` class provides validation helpers for performance measurement data, specifically for validating memory statistics and garbage collection statistics. It offers methods to validate, check validity, and ensure correctness of performance-related data structures.

### Usage Examples

```csharp
using System;
using DotnetServiceScaffold.Shared.Utilities;

// Example MemoryStats object
var memoryStats = new MemoryStats
{
    WorkingSetMb = 128,
    PrivateMemoryMb = 64,
    PeakWorkingSetMb = 256
};

// Validate memory stats and get error list
var memoryErrors = memoryStats.Validate();
if (memoryErrors.Count > 0)
{
    Console.WriteLine("Memory validation errors:");
    foreach (var error in memoryErrors)
    {
        Console.WriteLine($"- {error}");
    }
}
else
{
    Console.WriteLine("Memory stats are valid!");
}

// Check if memory stats are valid
if (memoryStats.IsValid())
{
    Console.WriteLine("Memory stats passed validation");
}

// Ensure memory stats are valid (throws if invalid)
memoryStats.EnsureValid();

// Example GarbageCollectionStats object
var gcStats = new GarbageCollectionStats
{
    Gen0Collections = 5,
    Gen1Collections = 2,
    Gen2Collections = 1,
    TotalMemoryBytes = 1024 * 1024 * 100 // 100 MB
};

// Validate GC stats and get error list
var gcErrors = gcStats.Validate();
if (gcErrors.Count > 0)
{
    Console.WriteLine("GC validation errors:");
    foreach (var error in gcErrors)
    {
        Console.WriteLine($"- {error}");
    }
}

// Check if GC stats are valid
if (gcStats.IsValid())
{
    Console.WriteLine("GC stats passed validation");
}


// Ensure GC stats are valid (throws if invalid)
gcStats.EnsureValid();
```

## ServiceScaffoldExceptionValidation

The `ServiceScaffoldExceptionValidation` class provides a suite of static extension methods to validate `ServiceScaffoldException` and its derived types. It ensures that these exception instances contain valid error codes and messages, and provides mechanisms to check validity or enforce it by throwing an `ArgumentException` if validation fails.

### Usage Example

```csharp
using System;
using System.Collections.Generic;
using DotnetServiceScaffold.Domain.Exceptions;

// Define an invalid exception instance
var invalidException = new ServiceValidationException(
    message: "", // Empty message is invalid
    errors: new List<string>() // Empty errors is invalid
);

// Check if valid
bool isValid = invalidException.IsValid();
Console.WriteLine($"Is valid: {isValid}"); // false

// Validate and get problems
var problems = invalidException.Validate();
Console.WriteLine($"Found {problems.Count} problems:");
foreach (var problem in problems)
{
    Console.WriteLine($"- {problem}");
}

// Enforce valid state (throws ArgumentException)
try
{
    invalidException.EnsureValid();
}
catch (ArgumentException ex)
{
    Console.WriteLine($"Validation failed: {ex.Message}");
}
```

```
## UserRepositoryTestsExtensions

`UserRepositoryTestsExtensions` provides a set of static helper methods for `UserRepositoryTests` to streamline integration tests. It simplifies creating test users, verifying their existence, and managing multiple users in the database, ensuring clean and maintainable test setups for `UserRepository`.

### Usage Example

```csharp
using System.Threading.Tasks;
using Xunit;
using FluentAssertions;
using DotnetServiceScaffold.Infrastructure.Data.Repository;

// This example assumes it is within a method of a class inheriting from UserRepositoryTests
[Fact]
public async Task ShouldPerformUserTestOperations()
{
    // Create a test user and get the repository instance
    var (user, repository) = await this.CreateTestUserWithResultAsync("jdoe", "jdoe@example.com");

    // Assert the user exists in the database
    await this.AssertUserExistsAsync(repository, "jdoe", "jdoe@example.com");

    // Check if user exists by email
    bool exists = await this.AssertUserWithEmailExistsAsync(repository, "jdoe@example.com");
    exists.Should().BeTrue();
}
```


## ProblemDetailsFactory
The `ProblemDetailsFactory` class provides static methods to create RFC 7807 compliant Problem Details objects for HTTP responses.
It includes two overloads: one that takes explicit parameters and another that derives details from an exception.

Example usage:
   var problem = ProblemDetailsFactory.CreateProblemDetails(
       httpContext,
       400,
       title: "Invalid input",
       detail: "The provided email address is malformed.",
       type: "https://example.com/probs/input-validation",
       instance: "/api/users/123",
       extensions: new Dictionary<string, object?> { { "attempt", 3 } });

## IAuditLogRepository
The `IAuditLogRepository` interface provides methods for querying and managing audit log entries, including filtering, pagination, and deletion of old logs.
It extends the base `IRepository<AuditLog>` and includes specialized methods for retrieving logs by user, entity, date range, and more.

Example usage:
var auditLogRepository = serviceProvider.GetRequiredService<IAuditLogRepository>();
var result = await auditLogRepository.GetFilteredAsync(
    predicate: log => log.UserId == userId,
    page: 1,
    pageSize: 20);

// Access paginated results
var auditLogs = result.Items;
int currentPage = result.Page;
int pageSize = result.PageSize;
int totalCount = result.TotalCount;
int totalPages = result.TotalPages;

## HttpClientFactoryTests

`HttpClientFactoryTests` is an xUnit test fixture that verifies client defaults, custom client names, authentication headers, base URLs, input validation, and independence between created `HttpClient` instances. Its public test methods can also be invoked directly when diagnosing the HTTP client factory behavior, and disposing the fixture releases its service provider.

### Usage Example

```csharp
using DotnetServiceScaffold.Tests;

using var tests = new HttpClientFactoryTests();

tests.CreateClient_WithDefaultName_ReturnsConfiguredHttpClient();
tests.CreateAuthenticatedClient_WithValidApiKey_AddsApiKeyHeader();
tests.CreateBearerClient_WithValidToken_AddsAuthorizationHeader();
tests.CreateClientWithBaseUrl_WithTrailingSlash_HandlesCorrectly();
```

## HttpClientFactoryValidationTests

`HttpClientFactoryValidationTests` is an xUnit test fixture that verifies null handling and the validation rules for client names, API keys, bearer tokens, and base URLs. Its public test methods cover both problem-list results and the exceptions raised by the corresponding ensure-valid operations, and they can be invoked directly when diagnosing validation behavior.

### Usage Example

```csharp
using DotnetServiceScaffold.Tests;

var tests = new HttpClientFactoryValidationTests();

tests.IsValid_NullFactory_ReturnsFalse();
tests.ValidateCreateClient_ValidName_ReturnsEmpty();
tests.ValidateCreateAuthenticatedClient_NullApiKey_ReturnsProblem();
tests.ValidateCreateBearerClient_TokenTooLong_ReturnsProblem();
tests.ValidateCreateClientWithBaseUrl_WrongScheme_ReturnsProblem();
tests.EnsureValidCreateClientWithBaseUrl_InvalidParameters_ThrowsArgumentException();
```


## ProblemDetailsFactoryTests

`ProblemDetailsFactoryTests` is an xUnit test fixture that verifies the behavior of the ProblemDetailsFactory class.
It tests the creation of problem details objects, including setting default type, trace IDs, error codes, custom extensions,
JSON serialization, and compliance with RFC 7807.

### Usage Example

```csharp
using DotnetServiceScaffold.Tests;

var tests = new ProblemDetailsFactoryTests();

tests.CreateProblemDetails_ShouldCreateValidProblemDetails();
tests.CreateProblemDetails_ShouldSetDefaultTypeToAboutBlank();
tests.CreateProblemDetails_ShouldIncludeTraceIdFromActivity();
tests.CreateProblemDetails_ShouldIncludeTraceIdFromHttpContext();
tests.CreateProblemDetails_ShouldIncludeErrorCodeFromServiceScaffoldException();
tests.CreateProblemDetails_ShouldIncludeCustomExtensions();
tests.ProblemDetails_ShouldSerializeToJsonWithCamelCase().GetAwaiter().GetResult();
tests.ProblemDetails_ShouldIncludeAllRequiredRfc7807Fields();
tests.ProblemDetails_ShouldHaveCorrectContentType();
```


## ProblemDetailsFactoryTests

`ProblemDetailsFactoryTests` is an xUnit test fixture that verifies the behavior of the ProblemDetailsFactory class.
It tests the creation of problem details objects, including setting default type, trace IDs, error codes, custom extensions,
JSON serialization, and compliance with RFC 7807.

### Usage Example

```csharp
using DotnetServiceScaffold.Tests;

var tests = new ProblemDetailsFactoryTests();

tests.CreateProblemDetails_ShouldCreateValidProblemDetails();
tests.CreateProblemDetails_ShouldSetDefaultTypeToAboutBlank();
tests.CreateProblemDetails_ShouldIncludeTraceIdFromActivity();
tests.CreateProblemDetails_ShouldIncludeTraceIdFromHttpContext();
tests.CreateProblemDetails_ShouldIncludeErrorCodeFromServiceScaffoldException();
tests.CreateProblemDetails_ShouldIncludeCustomExtensions();
tests.ProblemDetails_ShouldSerializeToJsonWithCamelCase().GetAwaiter().GetResult();
tests.ProblemDetails_ShouldIncludeAllRequiredRfc7807Fields();
tests.ProblemDetails_ShouldHaveCorrectContentType();
```

## ExternalApiClientTests

`ExternalApiClientTests` is an xUnit test fixture that verifies the HTTP GET, POST, and DELETE behavior of the `ExternalApiClient` class against a mocked `HttpMessageHandler`. It confirms that successful responses are deserialized into typed objects, that a no-content DELETE is reported as successful, and that an unsuccessful GET response throws `HttpRequestException`. The fixture also implements value-based equality over its `Id`, `Name`, and `Status` properties so instances can be compared by their identifying values.

### Usage Example

```csharp
using System;
using System.Threading.Tasks;
using DotnetServiceScaffold.Tests;

public class ExternalApiClientTestsDemo
{
    public async Task DemonstrateAsync()
    {
        var tests = new ExternalApiClientTests
        {
            Id = 42,
            Name = "Sample",
            Status = "Active"
        };

        await tests.GetAsync_ValidRequest_ReturnsDeserializedObject();
        await tests.PostAsync_ValidRequest_ReturnsDeserializedObject();
        await tests.DeleteAsync_ValidRequest_ReturnsTrue();
        await tests.GetAsync_UnsuccessfulResponse_ThrowsHttpRequestException();
    }
}
```

This example shows how the fixture is constructed with identifying values and how each of its public test methods is invoked to exercise the GET, POST, and DELETE paths of the `ExternalApiClient`.


## LogContextServiceJsonExtensionsTests

`LogContextServiceJsonExtensionsTests` is an xUnit test fixture that verifies the JSON serialization and deserialization behavior of the `LogContextServiceJsonExtensions` class. It tests conversion of `LogContextService` instances to and from JSON strings, including handling of null values, empty strings, invalid JSON, and formatted output with indentation.

### Usage Example

```csharp
using System;
using System.Collections.Generic;
using System.Text.Json;
using DotnetServiceScaffold.Infrastructure.Logging;
using DotnetServiceScaffold.Tests.Logging;

public class LogContextServiceJsonExtensionsTestsDemo
{
    public void Demonstrate()
    {
        var tests = new LogContextServiceJsonExtensionsTests();
        
        // Test serialization with valid service
        tests.ToJson_WithValidService_ReturnsCorrectJson();
        
        // Test serialization with indentation
        tests.ToJson_WithIndentation_ProducesIndentedJson();
        
        // Test deserialization from valid JSON
        tests.FromJson_ValidJson_ReturnsServiceWithProperties();
        
        // Test TryFromJson with valid JSON
        tests.TryFromJson_ValidJson_ReturnsTrueAndService();
        
        // Test error cases
        try { tests.ToJson_NullService_ThrowsArgumentNullException(); }
        catch (ArgumentNullException) { /* Expected */ }
        
        try { tests.FromJson_NullJson_ThrowsArgumentNullException(); }
        catch (ArgumentNullException) { /* Expected */ }
        
        tests.FromJson_EmptyJson_ReturnsNull();
        tests.TryFromJson_InvalidJson_ReturnsFalse();
        tests.TryFromJson_EmptyJson_ReturnsFalse();
    }
}
```

This example shows how the test fixture is constructed and how each of its public test methods is invoked to verify the JSON extension methods' behavior under various conditions.


## EncryptionUtilityTests

`EncryptionUtilityTests` is an xUnit test fixture that verifies the cryptographic operations in the `EncryptionUtility` class. It tests password hashing and verification, AES encryption and decryption, secure random byte and token generation, and HMAC-SHA256 and SHA256 hash computation. The fixture ensures that cryptographic operations work correctly for valid inputs and properly handle error conditions such as null/empty values and invalid key lengths.

### Usage Example

```csharp
using DotnetServiceScaffold.Tests.Shared.Utilities;

public class EncryptionUtilityTestsDemo
{
    public void Demonstrate()
    {
        var tests = new EncryptionUtilityTests();
        
        // Test password hashing round-trip
        tests.HashPassword_VerifyPassword_RoundTrip_Success();
        
        // Test different passwords produce different hashes
        tests.HashPassword_DifferentInputs_DifferentOutputs();
        
        // Test AES encryption round-trip
        tests.EncryptAes_DecryptAes_RoundTrip_Success();
        
        // Test different plaintexts produce different ciphertexts
        tests.EncryptAes_DifferentInputs_DifferentOutputs();
        
        // Test secure token generation
        tests.GenerateSecureToken_ProducesUrlSafeBase64();
        tests.GenerateSecureToken_DefaultLength();
        
        // Test HMAC-SHA256 consistency
        tests.ComputeHmacSha256_SameInputs_SameOutput();
        tests.ComputeHmacSha256_DifferentInputs_DifferentOutputs();
        
        // Test SHA256 consistency
        tests.ComputeSha256_SameInputs_SameOutput();
        tests.ComputeSha256_DifferentInputs_DifferentOutputs();
    }
}
```

This example shows how the test fixture is constructed and how each of its public test methods is invoked to verify the encryption utility's behavior under various conditions.

## License

This project is licensed under the MIT License - see the [LICENSE](LICENSE) file for details.
