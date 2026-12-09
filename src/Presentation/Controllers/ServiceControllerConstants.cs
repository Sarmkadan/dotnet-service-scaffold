#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

namespace DotnetServiceScaffold.Presentation.Controllers;

/// <summary>
/// Constants for ServiceController to avoid magic values.
/// </summary>
internal static class ServiceControllerConstants
{
    // Routing and content negotiation
    public const string BaseRoute = "api/[controller]";
    public const string JsonContentType = "application/json";
    public const string ServiceIdRoute = "{serviceId}";
    public const string RegisterRoute = "register";
    public const string DisableRoute = ServiceIdRoute + "/disable";
    public const string EnableRoute = ServiceIdRoute + "/enable";
    public const string DeregisterRoute = ServiceIdRoute + "/registration";
    public const string OwnerRoute = "owner/{ownerId}";
    public const string UnhealthyRoute = "health/unhealthy";

    // Formatting
    public const string SuccessRateFormat = "F2";
    public const string PercentSymbol = "%";
    public const string ValidationErrorSeparator = ", ";

    // Error responses
    public const string ValidationFailedMessage = "Validation failed";
    public const string RegistrationFailedMessage = "Registration failed";
    public const string ServiceNotFoundMessage = "Service not found";
    public const string RetrieveServiceErrorMessage = "Error retrieving service";
    public const string ListServicesErrorMessage = "Error listing services";
    public const string RetrieveOwnerServicesErrorMessage = "Error retrieving services";
    public const string DisableServiceErrorMessage = "Error disabling service";
    public const string EnableServiceErrorMessage = "Error enabling service";
    public const string DeregisterServiceErrorMessage = "Error deregistering service";
    public const string RetrieveUnhealthyServicesErrorMessage = "Error retrieving unhealthy services";

    // Log messages
    public const string LogRegistrationValidationError = "Service registration validation error: {Errors}";
    public const string LogRegistrationError = "Service registration error";
    public const string LogServiceNotFound = "Service not found: {ServiceId}";
    public const string LogRetrieveServiceError = "Error retrieving service {ServiceId}";
    public const string LogListServicesError = "Error listing services";
    public const string LogRetrieveOwnerServicesError = "Error retrieving services for owner {OwnerId}";
    public const string LogDisableServiceError = "Error disabling service {ServiceId}";
    public const string LogEnableServiceError = "Error enabling service {ServiceId}";
    public const string LogServiceNotFoundForDeregistration = "Service not found for deregistration: {ServiceId}";
    public const string LogDeregisterServiceError = "Error deregistering service {ServiceId}";
    public const string LogRetrieveUnhealthyServicesError = "Error retrieving unhealthy services";
}
