using System.Globalization;

using Kentico.Xperience.Labs.Webhooks.Admin.Logging;
using Kentico.Xperience.Labs.Webhooks.Admin.Transport;

using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Outgoing.Delivery;

/// <summary>
/// Groups buffered deliveries per webhook in buffer order and leaves out dropped ones (pure).
/// </summary>
internal static class WebhookDeliveryPlanner
{
    public static IReadOnlyList<(int WebhookId, IReadOnlyList<PendingDelivery> Deliveries)> Plan(IEnumerable<PendingDelivery> items, Func<PendingDelivery, bool> isDropped) =>
        [.. items
            .Where(i => !isDropped(i))
            .GroupBy(i => i.WebhookId)
            .Select(g => (g.Key, (IReadOnlyList<PendingDelivery>)[.. g]))];

    /// <summary>
    /// The envelope as stored: with its sequence number and ordering key.
    /// </summary>
    public static NewDelivery ToNewDelivery(PendingDelivery item, long sequenceNumber)
    {
        var envelope = new WebhookEnvelope
        {
            Id = item.Envelope.Id,
            Type = item.Envelope.Type,
            Timestamp = item.Envelope.Timestamp,
            Data = item.Envelope.Data,
            Source = item.Envelope.Source,
            OrderingKey = item.Envelope.OrderingKey,
            SequenceNumber = sequenceNumber,
        };

        return new NewDelivery(item.WebhookId, envelope.Id, envelope.Type, envelope.ToStorageJson(), sequenceNumber, Truncate(envelope.OrderingKey, 200));
    }

    private static string? Truncate(string? value, int length) => value is null || value.Length <= length ? value : value[..length];
}

/// <summary>
/// Flush of the buffer: allocates per-webhook sequence numbers (one UPDATE ... OUTPUT per webhook), bulk-inserts the
/// deliveries, and enqueues their IDs to the outbox. A failed enqueue leaves Pending deliveries without a message;
/// the stalled-delivery requeue (scheduled task) picks them up.
/// </summary>
internal sealed class WebhookDeliveryWriter(
    WebhookDeliveryStore store,
    IWebhookOutbox outbox,
    WebhookDropList dropList,
    IOptionsMonitor<KenticoLabsWebhooksOptions> options,
    IWebhooksEventLogger logger)
{
    public int Write(IReadOnlyList<PendingDelivery> items)
    {
        int written = 0;
        foreach (var chunk in items.Chunk(Math.Max(1, options.CurrentValue.Buffer.MaxBatchSize)))
        {
            written += WriteChunk(chunk);
        }

        return written;
    }

    private int WriteChunk(IReadOnlyList<PendingDelivery> items)
    {
        var rows = new List<NewDelivery>(items.Count);
        try
        {
            foreach (var (webhookId, deliveries) in WebhookDeliveryPlanner.Plan(items, dropList.IsDropped))
            {
                long? first = store.AllocateSequenceNumbers(webhookId, deliveries.Count);
                if (first is null)
                {
                    // Webhook deleted since the events were buffered.
                    continue;
                }

                rows.AddRange(deliveries.Select((d, i) => WebhookDeliveryPlanner.ToNewDelivery(d, first.Value + i)));
            }

            if (rows.Count == 0)
            {
                return 0;
            }

            var ids = store.Insert(rows);
            try
            {
                outbox.EnqueueAsync([.. ids.Select(id => id.ToString(CultureInfo.InvariantCulture))]).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                logger.LogException("ENQUEUE_FAILED", ex, $"{ids.Count} outgoing deliveries were stored but not queued; they are sent when stalled deliveries are requeued.");
            }

            return ids.Count;
        }
        catch (Exception ex)
        {
            logger.LogException("FLUSH_FAILED", ex, $"Could not store {items.Count} outgoing deliveries; they are lost.");
            return 0;
        }
    }
}
