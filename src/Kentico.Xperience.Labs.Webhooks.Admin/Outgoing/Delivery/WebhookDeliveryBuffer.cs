using System.Collections.Concurrent;

using CMS.Base;
using CMS.Core;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Outgoing.Delivery;

/// <summary>
/// An event for one webhook, waiting in the in-memory buffer.
/// </summary>
/// <param name="WebhookId">Outgoing webhook ID.</param>
/// <param name="Envelope">The event (sequence number not assigned yet).</param>
/// <param name="BufferedAt">When it was buffered (UTC).</param>
internal sealed record PendingDelivery(int WebhookId, WebhookEnvelope Envelope, DateTimeOffset BufferedAt);

/// <summary>
/// In-memory buffer of outgoing deliveries, flushed to the database every <see cref="WebhookBufferOptions.FlushInterval"/>.
/// One per instance; deliveries still buffered are lost if the process stops before a flush.
/// </summary>
internal interface IWebhookDeliveryBuffer
{
    public void Add(PendingDelivery delivery);

    /// <summary>
    /// Writes buffered deliveries now (on this instance).
    /// </summary>
    public void FlushNow();

    /// <summary>
    /// Discards deliveries of the webhook buffered until now (on this instance).
    /// </summary>
    public void Drop(int webhookId);

    /// <summary>
    /// Changes the flush interval (on this instance).
    /// </summary>
    public void SetFlushInterval(TimeSpan interval);
}

/// <summary>
/// Webhooks whose buffered deliveries were dropped, with the time of the drop. Deliveries buffered before that time are discarded at flush.
/// </summary>
internal sealed class WebhookDropList(TimeProvider timeProvider)
{
    private static readonly TimeSpan keep = TimeSpan.FromMinutes(10);

    private readonly ConcurrentDictionary<int, DateTimeOffset> dropped = new();

    public void Drop(int webhookId)
    {
        var now = timeProvider.GetUtcNow();
        dropped[webhookId] = now;

        foreach (var (id, when) in dropped)
        {
            if (now - when > keep)
            {
                dropped.TryRemove(id, out _);
            }
        }
    }

    public bool IsDropped(PendingDelivery delivery) =>
        dropped.TryGetValue(delivery.WebhookId, out var when) && delivery.BufferedAt <= when;
}

/// <summary>
/// <see cref="IWebhookDeliveryBuffer"/> over <see cref="WebhookDeliveryBufferWorker"/>.
/// </summary>
internal sealed class ThreadQueueWebhookDeliveryBuffer(WebhookDropList dropList) : IWebhookDeliveryBuffer
{
    public void Add(PendingDelivery delivery) => WebhookDeliveryBufferWorker.Current.Enqueue(delivery, true);

    public void FlushNow() => WebhookDeliveryBufferWorker.Current.Flush();

    public void Drop(int webhookId) => dropList.Drop(webhookId);

    public void SetFlushInterval(TimeSpan interval) => WebhookDeliveryBufferWorker.FlushInterval = interval;
}

/// <summary>
/// <see cref="ThreadQueueWorker{TItem, TWorker}"/> that writes buffered deliveries with <see cref="WebhookDeliveryWriter"/>.
/// Flushes on application shutdown.
/// </summary>
internal sealed class WebhookDeliveryBufferWorker : ThreadQueueWorker<PendingDelivery, WebhookDeliveryBufferWorker>
{
    private static long flushIntervalMs = 1000;

    /// <summary>
    /// Flush interval; read on every wait, so changes apply from the next run.
    /// </summary>
    public static TimeSpan FlushInterval
    {
        get => TimeSpan.FromMilliseconds(Interlocked.Read(ref flushIntervalMs));
        set => Interlocked.Exchange(ref flushIntervalMs, Math.Max(100, (long)value.TotalMilliseconds));
    }

    protected override int DefaultInterval => (int)Math.Min(int.MaxValue, Interlocked.Read(ref flushIntervalMs));

    public void Flush() => RunProcess();

    protected override void ProcessItem(PendingDelivery item)
    {
        // Items are written in batches by ProcessItems.
    }

    protected override int ProcessItems(IEnumerable<PendingDelivery> items)
    {
        var list = items.ToList();

        return list.Count == 0 ? 0 : Service.Resolve<WebhookDeliveryWriter>().Write(list);
    }

    protected override void Finish() => RunProcess();
}
