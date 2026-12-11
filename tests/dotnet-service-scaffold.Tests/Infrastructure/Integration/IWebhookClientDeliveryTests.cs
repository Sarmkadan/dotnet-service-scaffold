#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

namespace DotnetServiceScaffold.Tests.Infrastructure.Integration;

/// <summary>
/// Interface for unit tests of <see cref="DotnetServiceScaffold.Infrastructure.Integration.WebhookClient"/> delivery, retry, signing and dead-letter replay.
/// </summary>
public interface IWebhookClientDeliveryTests
{
    Task DeliverAsync_FirstAttemptSucceeds_ReturnsDeliveredWithSingleAttempt();
    Task DeliverAsync_TransientFailuresThenSuccess_RetriesUntilDelivered();
    Task DeliverAsync_NonRetryableStatus_DeadLetteredAfterSingleAttempt();
    Task DeliverAsync_RetriesExhausted_PersistsDeadLetterWithAllAttempts();
    Task DeliverAsync_CallerCancelled_ReturnsCancelledAndPersistsNothing();
    Task DeliverAsync_SecretProvided_SignsTimestampWebhookIdAndBodyWithHmacSha256();
    Task ReplayDeadLetterAsync_Succeeds_ContinuesNumberingAndResolves();
    Task ReplayDeadLetterAsync_AlreadyResolved_ThrowsInvalidOperationException();
    Task ValidateWebhookUrl_UnsafeOrUnsupportedUrl_ThrowsArgumentException(string webhookUrl);
}
