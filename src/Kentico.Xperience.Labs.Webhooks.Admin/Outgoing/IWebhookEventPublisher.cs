namespace Kentico.Xperience.Labs.Webhooks.Admin.Outgoing;

/// <summary>
/// Raises custom events (event type <c>custom.&lt;name&gt;</c>) that outgoing webhooks can subscribe to.
/// </summary>
public interface IWebhookEventPublisher
{
    /// <summary>
    /// Queues a <c>custom.<paramref name="customEventName"/></c> event for every matching outgoing webhook.
    /// Returns once the event is buffered; sending happens in the background.
    /// </summary>
    /// <param name="customEventName">Event name without the <c>custom.</c> prefix, for example <c>order-shipped</c>.</param>
    /// <param name="data">Event data, serialized to JSON as the envelope's <c>data</c>.</param>
    /// <param name="orderingKey">Ordering key for webhooks that order per source object.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task PublishAsync(string customEventName, object data, string? orderingKey = null, CancellationToken cancellationToken = default);
}
