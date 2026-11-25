using System.Text.Json;

using Kentico.Xperience.Labs.Webhooks.Admin.Logging;
using Kentico.Xperience.Labs.Webhooks.Admin.Outgoing.Delivery;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Outgoing.Events;

/// <summary>
/// Turns an event into buffered deliveries for every matching subscription. Event sources call it; it never throws.
/// </summary>
internal interface IWebhookEventDispatcher
{
    /// <summary>
    /// Whether any active webhook subscribes to <paramref name="eventType"/>. Check it before collecting event data.
    /// </summary>
    public bool HasSubscribers(string eventType);

    /// <summary>
    /// Buffers one delivery per matching webhook. <paramref name="data"/> runs only when a webhook matches.
    /// </summary>
    /// <returns>Number of buffered deliveries.</returns>
    public int Raise(WebhookEventFacts facts, Func<object> data, WebhookEventSource? source, string? orderingKey);
}

internal sealed class WebhookEventDispatcher(
    IOutgoingSubscriptionCache subscriptions,
    IWebhookDeliveryBuffer buffer,
    TimeProvider timeProvider,
    IWebhooksEventLogger logger) : IWebhookEventDispatcher
{
    public bool HasSubscribers(string eventType)
    {
        try
        {
            return subscriptions.Get().HasSubscribers(eventType);
        }
        catch (Exception ex)
        {
            logger.LogException("SUBSCRIPTIONS_FAILED", ex, "Could not load the active outgoing webhooks.");
            return false;
        }
    }

    public int Raise(WebhookEventFacts facts, Func<object> data, WebhookEventSource? source, string? orderingKey)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(data);

        try
        {
            var matches = subscriptions.Get().Match(facts);
            if (matches.Count == 0)
            {
                return 0;
            }

            var payload = ToJsonElement(data());
            var now = timeProvider.GetUtcNow();
            foreach (var subscription in matches)
            {
                buffer.Add(new PendingDelivery(subscription.WebhookId, new WebhookEnvelope
                {
                    Id = WebhookEnvelope.NewMessageId(),
                    Type = facts.EventType,
                    Timestamp = now,
                    Data = payload,
                    Source = source,
                    OrderingKey = orderingKey,
                }, now));
            }

            return matches.Count;
        }
        catch (Exception ex)
        {
            logger.LogException("EVENT_FAILED", ex, $"Could not queue the '{facts.EventType}' event for outgoing webhooks.");
            return 0;
        }
    }

    internal static JsonElement ToJsonElement(object data) =>
        data switch
        {
            JsonElement element => element.Clone(),
            _ => JsonSerializer.SerializeToElement(data, data.GetType(), Components.WebhookSettingsSerializer.Options),
        };
}
