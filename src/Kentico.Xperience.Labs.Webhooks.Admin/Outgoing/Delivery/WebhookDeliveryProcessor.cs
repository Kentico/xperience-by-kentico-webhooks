using System.Globalization;

using CMS.DataEngine;

using Kentico.Xperience.Labs.Webhooks.Admin.Components;
using Kentico.Xperience.Labs.Webhooks.Admin.Data;
using Kentico.Xperience.Labs.Webhooks.Admin.Logging;
using Kentico.Xperience.Labs.Webhooks.Admin.Operations;
using Kentico.Xperience.Labs.Webhooks.Admin.Transport;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Outgoing.Delivery;

/// <summary>
/// Handles one outbox message (a delivery ID): checks the delivery and its webhook, claims it in order, sends it
/// (with following deliveries when batching), and records the outcome: success, retry with backoff, or – after the last
/// attempt – Failed delivery, Blocked webhook, and the message in the dead-letter queue.
/// </summary>
internal sealed class WebhookDeliveryProcessor(
    WebhookDeliveryStore store,
    IWebhookOutbox outbox,
    IInfoProvider<OutgoingWebhookInfo> webhookProvider,
    IWebhookComponentRegistry registry,
    IWebhookRequestSender sender,
    IWebhookCallLogWriter callLog,
    IWebhooksEventLogger logger,
    IOptionsMonitor<KenticoLabsWebhooksOptions> options,
    IServiceScopeFactory scopeFactory,
    IWebhookBlockedNotifier notifier)
{
    // Longest wait for a message whose delivery waits behind an older delivery that is due later.
    private static readonly TimeSpan maxWaitBehind = TimeSpan.FromMinutes(5);

    internal static readonly string InstanceName = $"{Environment.MachineName}/{Environment.ProcessId}";

    public async Task ProcessAsync(WebhookQueueMessage message, CancellationToken cancellationToken)
    {
        var settings = options.CurrentValue;
        if (!int.TryParse(message.Body, NumberStyles.None, CultureInfo.InvariantCulture, out int deliveryId))
        {
            await outbox.DeadLetterAsync(message, "The message is not a delivery ID.", cancellationToken);
            return;
        }

        var state = store.Load(deliveryId);
        if (state is null || state.Status is WebhookDeliveryStatus.Succeeded or WebhookDeliveryStatus.Skipped or WebhookDeliveryStatus.Dropped or WebhookDeliveryStatus.Failed)
        {
            // Deleted, or already finished (duplicate message, batch member, or replay message of an earlier round).
            await outbox.CompleteAsync(message, cancellationToken);
            return;
        }

        if (!state.WebhookExists || !state.WebhookEnabled || !string.Equals(state.WebhookEnabledEnvironment, settings.EnvironmentName, StringComparison.Ordinal))
        {
            store.MarkDropped([deliveryId], state.WebhookExists ? "The webhook is disabled in this environment." : "The webhook was deleted.");
            await outbox.CompleteAsync(message, cancellationToken);
            return;
        }

        if (state.WebhookStatus == OutgoingWebhookState.Blocked)
        {
            await outbox.AbandonAsync(message, settings.Sender.BlockedRecheckDelay, cancellationToken);
            return;
        }

        var now = store.Now();
        if (state.NextAttemptWhen is { } next && next > now)
        {
            await outbox.AbandonAsync(message, next - now, cancellationToken);
            return;
        }

        var webhook = await webhookProvider.GetAsync(state.WebhookId, cancellationToken);
        if (webhook is null)
        {
            store.MarkDropped([deliveryId], "The webhook was deleted.");
            await outbox.CompleteAsync(message, cancellationToken);
            return;
        }

        var timeout = webhook.OutgoingWebhookTimeoutSeconds > 0 ? TimeSpan.FromSeconds(webhook.OutgoingWebhookTimeoutSeconds) : settings.Sender.DefaultTimeout;
        var claimDuration = timeout + TimeSpan.FromSeconds(30);
        var head = store.TryClaim(deliveryId, state.OrderingMode, InstanceName, claimDuration);
        if (head is null)
        {
            await outbox.AbandonAsync(message, WaitDelay(state, now, settings.Sender), cancellationToken);
            return;
        }

        var claimed = new List<ClaimedDelivery> { head };
        if (state.OrderingMode == WebhookOrderingMode.StrictPerWebhook && webhook.OutgoingWebhookBatchingEnabled && SupportsBatching(webhook))
        {
            claimed.AddRange(store.ClaimFollowing(state.WebhookId, head.SequenceNumber, settings.Sender.MaxBatchDeliveries - 1, InstanceName, claimDuration));
        }

        await SendAsync(message, webhook, claimed, settings, cancellationToken);
    }

    private async Task SendAsync(WebhookQueueMessage message, OutgoingWebhookInfo webhook, List<ClaimedDelivery> claimed, KenticoLabsWebhooksOptions settings, CancellationToken cancellationToken)
    {
        var head = claimed[0];
        var envelopes = claimed.Select(c => WebhookEnvelope.FromStorageJson(c.EnvelopeJson)).ToList();
        var result = await sender.SendAsync(webhook, envelopes, head.AttemptCount, cancellationToken);

        int headCallLogId = WriteCallLog(webhook, claimed, result);

        if (result.Success)
        {
            store.MarkSucceeded(claimed.Select(c => c.DeliveryId), result.StatusCode ?? 200);
            store.RecordWebhookSuccess(webhook.OutgoingWebhookID);
            await outbox.CompleteAsync(message, cancellationToken);
            await KickNextAsync(webhook, head, cancellationToken);
            return;
        }

        store.Release(claimed.Skip(1).Select(c => c.DeliveryId));
        store.RecordWebhookFailure(webhook.OutgoingWebhookID);

        int maxAttempts = webhook.OutgoingWebhookMaxAttempts > 0 ? webhook.OutgoingWebhookMaxAttempts : settings.Sender.DefaultMaxAttempts;
        if (head.AttemptCount >= maxAttempts)
        {
            store.MarkFailed(head.DeliveryId, result.Error, result.StatusCode);
            store.BlockWebhook(webhook.OutgoingWebhookID, head.DeliveryId);
            logger.LogError(
                "WEBHOOK_BLOCKED",
                $"Outgoing webhook '{webhook.OutgoingWebhookName}' ({webhook.OutgoingWebhookCodeName}) is Blocked: delivery {head.DeliveryId} ({head.MessageId}) failed its last attempt ({head.AttemptCount} of {maxAttempts}). Last error: {result.Error}. Replay or skip the delivery to unblock the webhook.");
            await outbox.DeadLetterAsync(message, $"Delivery {head.DeliveryId} failed {head.AttemptCount} attempts. Last error: {result.Error}", cancellationToken);
            await notifier.NotifyAsync(new WebhookBlockedEvent(webhook.OutgoingWebhookID, webhook.OutgoingWebhookName, webhook.OutgoingWebhookCodeName, webhook.OutgoingWebhookNotifyUserGuids, head.DeliveryId, head.MessageId, result.Error, head.AttemptCount, headCallLogId), cancellationToken);
            return;
        }

        var delay = WebhookBackoff.GetDelay(head.AttemptCount, settings.Sender.BackoffBase, settings.Sender.BackoffMax, Random.Shared.NextDouble());
        store.MarkRetry(head.DeliveryId, store.Now() + delay, result.Error, result.StatusCode);
        await outbox.AbandonAsync(message, delay, cancellationToken);
    }

    // Returns the ID of the head row (0 when it could not be written).
    private int WriteCallLog(OutgoingWebhookInfo webhook, List<ClaimedDelivery> claimed, WebhookSendResult result)
    {
        var status = result.Success ? WebhookCallStatus.Succeeded : WebhookCallStatus.Failed;
        int headId = 0;
        for (int i = 0; i < claimed.Count; i++)
        {
            var delivery = claimed[i];
            bool head = i == 0;
            int id = callLog.Write(new WebhookCallLogEntry
            {
                Direction = WebhookCallDirection.Outgoing,
                WebhookId = webhook.OutgoingWebhookID,
                WebhookGuid = webhook.OutgoingWebhookGUID,
                Status = status,
                DeliveryId = delivery.DeliveryId,
                MessageId = delivery.MessageId,
                AttemptNumber = delivery.AttemptCount,
                HttpStatusCode = result.StatusCode,
                DurationMs = (int)result.Duration.TotalMilliseconds,
                RequestMethod = result.Method,
                RequestUrl = result.Url,
                Error = CallLogError(result, claimed, head),
                // Request and response details only once per request.
                IncludeDetails = head && !result.Success,
                RequestHeaders = head ? result.RequestHeaders : null,
                RequestBody = head ? result.RequestBody : default,
                RequestContentType = result.RequestContentType,
                ResponseHeaders = head ? result.ResponseHeaders : null,
                ResponseBody = head ? result.ResponseBody : default,
                ResponseContentType = result.ResponseContentType,
            });
            if (head)
            {
                headId = id;
            }
        }

        return headId;
    }

    /// <summary>
    /// After a success, queues the next Pending delivery of the webhook (or ordering key) right away, so deliveries
    /// waiting behind this one do not wait for their own retry delay.
    /// </summary>
    private async Task KickNextAsync(OutgoingWebhookInfo webhook, ClaimedDelivery head, CancellationToken cancellationToken)
    {
        try
        {
            bool perKey = string.Equals(webhook.OutgoingWebhookOrderingMode, nameof(WebhookOrderingMode.PerSourceObject), StringComparison.OrdinalIgnoreCase);
            if (perKey && head.OrderingKey is null)
            {
                return;
            }

            var next = store.GetPendingIds(webhook.OutgoingWebhookID, perKey ? head.OrderingKey : null, 1);
            if (next.Count > 0)
            {
                await outbox.EnqueueAsync([next[0].ToString(CultureInfo.InvariantCulture)], null, cancellationToken);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogException("KICK_FAILED", ex, $"Could not queue the next delivery of outgoing webhook {webhook.OutgoingWebhookID}; it is sent after its retry delay.");
        }
    }

    private TimeSpan WaitDelay(DeliveryState state, DateTime now, WebhookSenderOptions sender)
    {
        var due = store.GetBlockerDueTime(state);
        if (due is { } when && when > now)
        {
            var wait = when - now + sender.ClaimRetryDelay;
            return wait > maxWaitBehind ? maxWaitBehind : wait;
        }

        // Jitter so many waiting messages do not come back together.
        return sender.ClaimRetryDelay + TimeSpan.FromMilliseconds(Random.Shared.Next(0, 500));
    }

    private bool SupportsBatching(OutgoingWebhookInfo webhook)
    {
        if (registry.FindOutgoingTransformer(webhook.OutgoingWebhookTransformerCodeName) is null)
        {
            return false;
        }

        using var scope = scopeFactory.CreateScope();

        return registry.CreateOutgoingTransformer(webhook.OutgoingWebhookTransformerCodeName, scope.ServiceProvider).SupportsBatching;
    }

    private static string? CallLogError(WebhookSendResult result, List<ClaimedDelivery> claimed, bool head)
    {
        if (!head)
        {
            return Join(result.Error, $"Sent in a batch with delivery {claimed[0].DeliveryId} ({result.MessageId}).");
        }

        return claimed.Count > 1 ? Join(result.Error, $"Batch of {claimed.Count} deliveries ({result.MessageId}).") : result.Error;
    }

    private static string? Join(string? first, string second) => string.IsNullOrEmpty(first) ? second : $"{first} {second}";
}
