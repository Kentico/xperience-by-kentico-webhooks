namespace Kentico.Xperience.Labs.Webhooks.Admin.Outgoing;

/// <summary>
/// Administrator actions on outgoing deliveries. Replaying or skipping the delivery that blocked a webhook unblocks it.
/// </summary>
public interface IWebhookDeliveryService
{
    /// <summary>
    /// Sends a finished delivery (Failed, Skipped, Dropped, or Succeeded) again with a new round of attempts.
    /// It keeps its message ID and sequence number, so with strict ordering it goes before newer pending deliveries.
    /// </summary>
    public Task<WebhookDeliveryActionResult> ReplayAsync(int deliveryId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks a Failed or Pending delivery Skipped, so newer deliveries can go.
    /// </summary>
    public Task<WebhookDeliveryActionResult> SkipAsync(int deliveryId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Outcome of <see cref="IWebhookDeliveryService"/> actions.
/// </summary>
/// <param name="Success">Whether the delivery was changed.</param>
/// <param name="Message">What happened, for the administration.</param>
/// <param name="Unblocked">Whether the webhook went from Blocked to Active.</param>
public sealed record WebhookDeliveryActionResult(bool Success, string Message, bool Unblocked = false);
