using System.Globalization;

using CMS.Core;

using Kentico.Xperience.Labs.Webhooks.Admin.Data;
using Kentico.Xperience.Labs.Webhooks.Admin.Logging;

using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Outgoing.Delivery;

/// <summary>
/// Control signals that change in-memory state on every instance (web farm tasks): drop buffered deliveries of a
/// webhook, flush the buffer now, change the buffer settings. Deliveries themselves are never replicated.
/// </summary>
public interface IWebhookControlSignals
{
    /// <summary>
    /// Writes buffered deliveries to the database now, on every instance.
    /// </summary>
    public void FlushNow();

    /// <summary>
    /// Changes the buffer flush interval on every instance (until restart; configuration applies again after it).
    /// </summary>
    public void SetFlushInterval(TimeSpan interval);
}

internal enum WebhookControlSignal
{
    DropWebhook = 0,
    FlushNow = 1,
    SetFlushInterval = 2,
}

internal sealed class WebhookControlSignals(IWebhookDeliveryBuffer buffer, IWebFarmService webFarm, IWebhooksEventLogger logger) : IWebhookControlSignals
{
    public void FlushNow() => Signal(WebhookControlSignal.FlushNow, null);

    public void SetFlushInterval(TimeSpan interval)
    {
        if (interval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(interval), "The flush interval must be greater than 0.");
        }

        Signal(WebhookControlSignal.SetFlushInterval, ((long)interval.TotalMilliseconds).ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// Drops buffered deliveries of a disabled or deleted webhook on every instance.
    /// </summary>
    public void DropWebhook(int webhookId) => Signal(WebhookControlSignal.DropWebhook, webhookId.ToString(CultureInfo.InvariantCulture));

    /// <summary>
    /// Applies a signal on this instance (called locally and by <see cref="WebhookControlWebFarmTask"/>).
    /// </summary>
    public void Apply(WebhookControlSignal signal, string? argument)
    {
        switch (signal)
        {
            case WebhookControlSignal.DropWebhook:
                buffer.Drop(int.Parse(argument ?? "0", CultureInfo.InvariantCulture));
                break;
            case WebhookControlSignal.FlushNow:
                buffer.FlushNow();
                break;
            case WebhookControlSignal.SetFlushInterval:
                buffer.SetFlushInterval(TimeSpan.FromMilliseconds(long.Parse(argument ?? "1000", CultureInfo.InvariantCulture)));
                break;
            default:
                break;
        }
    }

    private void Signal(WebhookControlSignal signal, string? argument)
    {
        Apply(signal, argument);
        try
        {
            webFarm.CreateTask(new WebhookControlWebFarmTask { Signal = signal.ToString(), Argument = argument });
        }
        catch (Exception ex)
        {
            logger.LogException("WEB_FARM_SIGNAL_FAILED", ex, $"Could not send the '{signal}' signal to other instances.");
        }
    }
}

/// <summary>
/// Web farm task carrying a <see cref="WebhookControlSignal"/> to the other instances.
/// </summary>
internal sealed class WebhookControlWebFarmTask : WebFarmTaskBase
{
    public string? Signal { get; set; }

    public string? Argument { get; set; }

    public override void ExecuteTask()
    {
        if (Enum.TryParse<WebhookControlSignal>(Signal, out var signal))
        {
            Service.Resolve<WebhookControlSignals>().Apply(signal, Argument);
        }
    }
}

/// <summary>
/// Object events of outgoing webhooks: a webhook that is deleted or no longer enabled in this environment drops its
/// buffered deliveries (every instance) and its unfinished stored deliveries.
/// </summary>
internal sealed class OutgoingWebhookLifecycleHandler(
    WebhookControlSignals signals,
    WebhookDeliveryStore store,
    IOptionsMonitor<KenticoLabsWebhooksOptions> options,
    IWebhooksEventLogger logger)
{
    public void Register()
    {
        OutgoingWebhookInfo.TYPEINFO.Events.Update.After += (_, e) => OnUpdated((OutgoingWebhookInfo)e.Object);
        OutgoingWebhookInfo.TYPEINFO.Events.Delete.After += (_, e) => Drop((OutgoingWebhookInfo)e.Object, "The webhook was deleted.");
    }

    private void OnUpdated(OutgoingWebhookInfo webhook)
    {
        bool enabledHere = webhook.OutgoingWebhookEnabled
            && string.Equals(webhook.OutgoingWebhookEnabledEnvironment, options.CurrentValue.EnvironmentName, StringComparison.Ordinal);
        if (!enabledHere)
        {
            Drop(webhook, "The webhook was disabled.");
        }
    }

    private void Drop(OutgoingWebhookInfo webhook, string reason)
    {
        try
        {
            signals.DropWebhook(webhook.OutgoingWebhookID);
            int dropped = store.DropUnfinished(webhook.OutgoingWebhookID, reason);
            if (dropped > 0)
            {
                logger.LogInformation("DELIVERIES_DROPPED", $"{dropped} unsent deliveries of outgoing webhook '{webhook.OutgoingWebhookName}' were dropped. {reason}");
            }
        }
        catch (Exception ex)
        {
            logger.LogException("DROP_FAILED", ex, $"Could not drop the deliveries of outgoing webhook {webhook.OutgoingWebhookID}.");
        }
    }
}
