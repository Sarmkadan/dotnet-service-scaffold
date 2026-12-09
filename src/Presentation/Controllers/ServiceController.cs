#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using DotnetServiceScaffold.Application.Services;
using DotnetServiceScaffold.Domain.Exceptions;
using Microsoft.AspNetCore.Mvc;

namespace DotnetServiceScaffold.Presentation.Controllers;

/// <summary>
/// API endpoints for service registration and management.
/// </summary>
[ApiController]
[Route(ServiceControllerConstants.BaseRoute)]
[Produces(ServiceControllerConstants.JsonContentType)]
public class ServiceController : ControllerBase, IServiceController
{
    private readonly IServiceManagementService _serviceManagementService;
    private readonly ILogger<ServiceController> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="ServiceController"/> class.
    /// </summary>
    /// <param name="serviceManagementService">The service used to manage registered services.</param>
    /// <param name="logger">The logger used to record controller activity.</param>
    public ServiceController(
        IServiceManagementService serviceManagementService,
        ILogger<ServiceController> logger)
    {
        ArgumentNullException.ThrowIfNull(serviceManagementService);
        ArgumentNullException.ThrowIfNull(logger);
        _serviceManagementService = serviceManagementService;
        _logger = logger;
    }

    /// <summary>
    /// Registers a new service for monitoring.
    /// </summary>
    /// <param name="request">The service registration details.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the operation.</param>
    /// <returns>An action result containing the registered service.</returns>
    [HttpPost(ServiceControllerConstants.RegisterRoute)]
    [ProducesResponseType(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> RegisterService(
        [FromBody] RegisterServiceRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (!ModelState.IsValid)
            return BadRequest(ModelState);

        try
        {
            var service = await _serviceManagementService.RegisterServiceAsync(
                request.ServiceName,
                request.Endpoint,
                request.HealthCheckUrl,
                request.OwnerId,
                cancellationToken);

            return CreatedAtAction(nameof(GetService), new { serviceId = service.Id }, new
            {
                success = true,
                data = new
                {
                    service.Id,
                    service.ServiceName,
                    service.Endpoint,
                    service.Version,
                    service.CreatedAt
                }
            });
        }
        catch (ServiceValidationException ex)
        {
            _logger.LogWarning(
                ServiceControllerConstants.LogRegistrationValidationError,
                string.Join(ServiceControllerConstants.ValidationErrorSeparator, ex.Errors));
            return BadRequest(new { error = ServiceControllerConstants.ValidationFailedMessage, details = ex.Errors });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, ServiceControllerConstants.LogRegistrationError);
            return StatusCode(StatusCodes.Status500InternalServerError, new { error = ServiceControllerConstants.RegistrationFailedMessage });
        }
    }

    /// <summary>
    /// Retrieves service information by ID.
    /// </summary>
    /// <param name="serviceId">The identifier of the service to retrieve.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the operation.</param>
    /// <returns>An action result containing the service information.</returns>
    [HttpGet(ServiceControllerConstants.ServiceIdRoute)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetService(Guid serviceId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var service = await _serviceManagementService.GetServiceAsync(serviceId, cancellationToken);

            if (service is null)
            {
                _logger.LogWarning(ServiceControllerConstants.LogServiceNotFound, serviceId);
                return NotFound(new { error = ServiceControllerConstants.ServiceNotFoundMessage });
            }

            var successRate = await _serviceManagementService.GetServiceSuccessRateAsync(serviceId);

            return Ok(new
            {
                success = true,
                data = new
                {
                    service.Id,
                    service.ServiceName,
                    service.Endpoint,
                    service.Status,
                    service.Version,
                    service.IsEnabled,
                    successRate = successRate.ToString(ServiceControllerConstants.SuccessRateFormat) + ServiceControllerConstants.PercentSymbol,
                    service.LastHealthCheckAt,
                    service.CreatedAt
                }
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, ServiceControllerConstants.LogRetrieveServiceError, serviceId);
            return StatusCode(StatusCodes.Status500InternalServerError, new { error = ServiceControllerConstants.RetrieveServiceErrorMessage });
        }
    }

    /// <summary>
    /// Lists all registered services.
    /// </summary>
    /// <param name="cancellationToken">A token that can be used to cancel the operation.</param>
    /// <returns>An action result containing the registered services.</returns>
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> ListServices(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var services = await _serviceManagementService.GetAllServicesAsync(cancellationToken);

            return Ok(new
            {
                success = true,
                count = services.Count(),
                data = services.Select(s => new
                {
                    s.Id,
                    s.ServiceName,
                    s.Status,
                    s.IsEnabled,
                    s.CreatedAt
                })
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, ServiceControllerConstants.LogListServicesError);
            return StatusCode(StatusCodes.Status500InternalServerError, new { error = ServiceControllerConstants.ListServicesErrorMessage });
        }
    }

    /// <summary>
    /// Gets all services owned by a specific user.
    /// </summary>
    /// <param name="ownerId">The identifier of the service owner.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the operation.</param>
    /// <returns>An action result containing the services owned by the specified user.</returns>
    [HttpGet(ServiceControllerConstants.OwnerRoute)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetServicesByOwner(Guid ownerId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var services = await _serviceManagementService.GetServicesByOwnerAsync(ownerId, cancellationToken);

            return Ok(new
            {
                success = true,
                count = services.Count(),
                data = services.Select(s => new
                {
                    s.Id,
                    s.ServiceName,
                    s.Status,
                    s.CreatedAt
                })
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, ServiceControllerConstants.LogRetrieveOwnerServicesError, ownerId);
            return StatusCode(StatusCodes.Status500InternalServerError, new { error = ServiceControllerConstants.RetrieveOwnerServicesErrorMessage });
        }
    }

    /// <summary>
    /// Disables a service from monitoring.
    /// </summary>
    /// <param name="serviceId">The identifier of the service to disable.</param>
    /// <param name="request">The details describing why the service is being disabled.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the operation.</param>
    /// <returns>An action result containing the disabled service.</returns>
    [HttpPost(ServiceControllerConstants.DisableRoute)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DisableService(
        Guid serviceId,
        [FromBody] DisableServiceRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var service = await _serviceManagementService.DisableServiceAsync(serviceId, request.Reason, cancellationToken);

            return Ok(new
            {
                success = true,
                data = new
                {
                    service.Id,
                    service.ServiceName,
                    service.Status
                }
            });
        }
        catch (ServiceNotFoundException ex)
        {
            return NotFound(new { error = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, ServiceControllerConstants.LogDisableServiceError, serviceId);
            return StatusCode(StatusCodes.Status500InternalServerError, new { error = ServiceControllerConstants.DisableServiceErrorMessage });
        }
    }

    /// <summary>
    /// Enables a previously disabled service.
    /// </summary>
    /// <param name="serviceId">The identifier of the service to enable.</param>
    /// <returns>An action result containing the enabled service.</returns>
    [HttpPost(ServiceControllerConstants.EnableRoute)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> EnableService(Guid serviceId)
    {
        try
        {
            var service = await _serviceManagementService.EnableServiceAsync(serviceId);

            return Ok(new
            {
                success = true,
                data = new
                {
                    service.Id,
                    service.ServiceName,
                    service.Status
                }
            });
        }
        catch (ServiceNotFoundException ex)
        {
            return NotFound(new { error = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, ServiceControllerConstants.LogEnableServiceError, serviceId);
            return StatusCode(StatusCodes.Status500InternalServerError, new { error = ServiceControllerConstants.EnableServiceErrorMessage });
        }
    }

    /// <summary>
    /// Deregisters a service by removing it from monitoring.
    /// </summary>
    /// <param name="serviceId">The identifier of the service to deregister.</param>
    /// <returns>An action result indicating the outcome of the operation.</returns>
    [HttpDelete(ServiceControllerConstants.DeregisterRoute)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeregisterService(Guid serviceId)
    {
        try
        {
            await _serviceManagementService.UnregisterServiceAsync(serviceId);

            return NoContent();
        }
        catch (ServiceNotFoundException ex)
        {
            _logger.LogWarning(ServiceControllerConstants.LogServiceNotFoundForDeregistration, serviceId);
            return NotFound(new { error = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, ServiceControllerConstants.LogDeregisterServiceError, serviceId);
            return StatusCode(StatusCodes.Status500InternalServerError, new { error = ServiceControllerConstants.DeregisterServiceErrorMessage });
        }
    }

    /// <summary>
    /// Gets unhealthy services that need attention.
    /// </summary>
    /// <returns>An action result containing the unhealthy services.</returns>
    [HttpGet(ServiceControllerConstants.UnhealthyRoute)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetUnhealthyServices()
    {
        try
        {
            var services = await _serviceManagementService.GetUnhealthyServicesAsync();

            return Ok(new
            {
                success = true,
                count = services.Count(),
                data = services.Select(s => new
                {
                    s.Id,
                    s.ServiceName,
                    s.Status,
                    s.ConsecutiveFailures,
                    s.LastHealthCheckAt
                })
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, ServiceControllerConstants.LogRetrieveUnhealthyServicesError);
            return StatusCode(StatusCodes.Status500InternalServerError, new { error = ServiceControllerConstants.RetrieveUnhealthyServicesErrorMessage });
        }
    }
}

public record RegisterServiceRequest(string ServiceName, string Endpoint, string HealthCheckUrl, Guid OwnerId);
public record DisableServiceRequest(string Reason);
