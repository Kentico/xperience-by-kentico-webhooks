using CMS.DataEngine;

using Kentico.Xperience.Labs.Webhooks.Admin.Logging;
using Kentico.Xperience.Labs.Webhooks.Admin.Transport;

using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Outgoing.Delivery;

/// <summary>
/// Background sender, one per instance. Receives outbox messages and hands each to <see cref="WebhookDeliveryProcessor"/>,
/// at most <see cref="WebhookSenderOptions.MaxConcurrentSends"/> at a time. Starts after Xperience is initialized
/// (the module installer has run). Polls every <see cref="WebhookSenderOptions.PollInterval"/> while the queue is empty.
/// </summary>
internal sealed class WebhookDeliverySender(
    IWebhookOutbox outbox,
    WebhookDeliveryProcessor processor,
    IOptionsMonitor<KenticoLabsWebhooksOptions> options,
    IWebhooksEventLogger logger,
    WebhooksRuntimeState runtime) : ApplicationLifecycleBackgroundService
{
    protected override async Task ExecuteInternal(CancellationToken stoppingToken)
    {
        await runtime.WaitUntilReadyAsync(stoppingToken);
        if (!options.CurrentValue.Sender.Enabled)
        {
            return;
        }

        var running = new HashSet<Task>();
        while (!stoppingToken.IsCancellationRequested)
        {
            var sender = options.CurrentValue.Sender;
            running.RemoveWhere(t => t.IsCompleted);
            int free = sender.MaxConcurrentSends - running.Count;
            if (free <= 0)
            {
                await Task.WhenAny(running);
                continue;
            }

            IReadOnlyList<WebhookQueueMessage> messages;
            try
            {
                messages = await outbox.ReceiveAsync(free, sender.VisibilityTimeout, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogException("RECEIVE_FAILED", ex, "Could not receive outgoing deliveries from the queue; retrying.");
                await Delay(sender.PollInterval * 5, stoppingToken);
                continue;
            }

            if (messages.Count == 0)
            {
                await Delay(sender.PollInterval, stoppingToken);
                continue;
            }

            foreach (var message in messages)
            {
                running.Add(HandleAsync(message, stoppingToken));
            }
        }

        await Task.WhenAll(running);
    }

    private async Task HandleAsync(WebhookQueueMessage message, CancellationToken stoppingToken)
    {
        try
        {
            await processor.ProcessAsync(message, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutdown: the message becomes visible again after its visibility timeout.
        }
        catch (Exception ex)
        {
            logger.LogException("DELIVERY_FAILED", ex, $"Unexpected error handling outgoing delivery message '{message.Body}' (received {message.DequeueCount} times).");
            await GiveBackAsync(message, stoppingToken);
        }
    }

    private async Task GiveBackAsync(WebhookQueueMessage message, CancellationToken stoppingToken)
    {
        try
        {
            var sender = options.CurrentValue.Sender;
            if (message.DequeueCount >= sender.MaxDequeueCount)
            {
                await outbox.DeadLetterAsync(message, $"Handling failed {message.DequeueCount} times with unexpected errors (see the event log).", stoppingToken);
            }
            else
            {
                await outbox.AbandonAsync(message, sender.BackoffBase, stoppingToken);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The message comes back after its visibility timeout.
            logger.LogException("DELIVERY_RELEASE_FAILED", ex, $"Could not release outgoing delivery message '{message.Body}'.");
        }
    }

    private static async Task Delay(TimeSpan delay, CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(delay, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            // Stopping.
        }
    }
}

/// <summary>
/// Signals that the module installer and transport initialization finished, so background services may use the tables and queues.
/// </summary>
internal sealed class WebhooksRuntimeState
{
    private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void MarkReady() => ready.TrySetResult();

    public Task WaitUntilReadyAsync(CancellationToken cancellationToken) => ready.Task.WaitAsync(cancellationToken);
}
