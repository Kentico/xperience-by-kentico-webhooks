using System.Globalization;

using Kentico.Xperience.Labs.Webhooks.Admin.Data;
using Kentico.Xperience.Labs.Webhooks.Admin.Logging;
using Kentico.Xperience.Labs.Webhooks.Admin.Transport;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Outgoing.Delivery;

/// <summary>
/// <see cref="IWebhookDeliveryService"/>: changes the delivery row, unblocks the webhook when this delivery blocked it,
/// and queues the deliveries that can go now.
/// </summary>
internal sealed class WebhookDeliveryService(
    WebhookDeliveryStore store,
    IWebhookOutbox outbox,
    IWebhooksEventLogger logger) : IWebhookDeliveryService
{
    // Pending deliveries queued again after an unblock; the rest follow one by one after each success.
    private const int REQUEUE_AFTER_UNBLOCK = 1;

    public async Task<WebhookDeliveryActionResult> ReplayAsync(int deliveryId, CancellationToken cancellationToken = default)
    {
        var state = store.Load(deliveryId);
        if (state is null)
        {
            return new(false, $"Delivery {deliveryId} does not exist.");
        }
        if (!store.Reset(deliveryId))
        {
            return new(false, $"Delivery {deliveryId} is {state.Status}; only finished deliveries can be replayed.");
        }

        bool unblocked = store.UnblockWebhook(state.WebhookId, deliveryId);
        await outbox.EnqueueAsync([deliveryId.ToString(CultureInfo.InvariantCulture)], null, cancellationToken);
        logger.LogInformation("DELIVERY_REPLAYED", $"Delivery {deliveryId} ({state.MessageId}) of outgoing webhook {state.WebhookId} was queued again{(unblocked ? "; the webhook is Active again" : string.Empty)}.");

        return new(true, unblocked ? "The delivery was queued again and the webhook is active." : "The delivery was queued again.", unblocked);
    }

    public async Task<WebhookDeliveryActionResult> SkipAsync(int deliveryId, CancellationToken cancellationToken = default)
    {
        var state = store.Load(deliveryId);
        if (state is null)
        {
            return new(false, $"Delivery {deliveryId} does not exist.");
        }
        if (!store.Skip(deliveryId))
        {
            return new(false, $"Delivery {deliveryId} is {state.Status}; only failed or pending deliveries can be skipped.");
        }

        bool unblocked = store.UnblockWebhook(state.WebhookId, deliveryId);
        var next = store.GetPendingIds(state.WebhookId, state.OrderingMode == WebhookOrderingMode.PerSourceObject ? state.OrderingKey : null, REQUEUE_AFTER_UNBLOCK);
        if (next.Count > 0)
        {
            await outbox.EnqueueAsync([.. next.Select(id => id.ToString(CultureInfo.InvariantCulture))], null, cancellationToken);
        }
        logger.LogInformation("DELIVERY_SKIPPED", $"Delivery {deliveryId} ({state.MessageId}) of outgoing webhook {state.WebhookId} was skipped{(unblocked ? "; the webhook is Active again" : string.Empty)}.");

        return new(true, unblocked ? "The delivery was skipped and the webhook is active." : "The delivery was skipped.", unblocked);
    }
}
