using System.Collections.Concurrent;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Outgoing.Delivery;

/// <summary>
/// Limits repeated event log entries to one per key and interval, and counts the ones left out, so a flood of
/// identical problems (dropped deliveries, missing configuration) writes a few entries instead of one per event.
/// </summary>
internal sealed class WebhookLogThrottle<TKey>(TimeProvider timeProvider, TimeSpan interval)
    where TKey : notnull
{
    private readonly ConcurrentDictionary<TKey, Entry> entries = new();

    /// <summary>
    /// Whether to write the entry for <paramref name="key"/> now. When true, <paramref name="suppressed"/> is the number
    /// of entries left out since the last one; when false, this one is counted as left out.
    /// </summary>
    public bool ShouldLog(TKey key, out int suppressed)
    {
        var now = timeProvider.GetUtcNow();
        var entry = entries.GetOrAdd(key, _ => new Entry());
        lock (entry)
        {
            if (entry.LastLogged is { } last && now - last < interval)
            {
                entry.Suppressed++;
                suppressed = 0;
                return false;
            }

            entry.LastLogged = now;
            suppressed = entry.Suppressed;
            entry.Suppressed = 0;
            return true;
        }
    }

    private sealed class Entry
    {
        public DateTimeOffset? LastLogged { get; set; }

        public int Suppressed { get; set; }
    }
}
