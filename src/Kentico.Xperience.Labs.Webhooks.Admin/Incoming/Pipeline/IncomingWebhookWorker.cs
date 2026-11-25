using System.Text;

using CMS.DataEngine;

using Kentico.Xperience.Labs.Webhooks.Admin.Components;
using Kentico.Xperience.Labs.Webhooks.Admin.Data;
using Kentico.Xperience.Labs.Webhooks.Admin.Logging;
using Kentico.Xperience.Labs.Webhooks.Admin.Outgoing.Delivery;
using Kentico.Xperience.Labs.Webhooks.Admin.Transport;

using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Incoming.Pipeline;

/// <summary>
/// Handles one inbox message: runs the processor, then completes the message (success, rejection, dropped webhook),
/// returns it to the queue with a backoff delay (retry later, failure, timeout), or moves it to the dead-letter queue
/// after <see cref="WebhookIncomingOptions.MaxAttempts"/>. Each run writes a call log row.
/// </summary>
internal sealed class IncomingWebhookQueueProcessor(
    IWebhookInbox inbox,
    IIncomingWebhookCache webhooks,
    IIncomingPayloadStore payloads,
    IWebhookComponentRegistry registry,
    IIncomingWebhookProcessorRunner runner,
    IIncomingWebhookStore store,
    IWebhookCallLogWriter callLog,
    IOptionsMonitor<KenticoLabsWebhooksOptions> options,
    TimeProvider timeProvider)
{
    public async Task ProcessAsync(WebhookQueueMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        var queued = IncomingQueueMessage.TryParse(message.Body);
        if (queued is null)
        {
            await inbox.DeadLetterAsync(message, "The message is not a queued incoming webhook call.", cancellationToken);
            return;
        }

        var incoming = options.CurrentValue.Incoming;
        int attempt = Math.Max(1, message.DequeueCount);
        var webhook = webhooks.Find(queued.WebhookGuid);
        if (webhook is not { EnabledHere: true })
        {
            Log(queued, webhook?.Id ?? queued.WebhookId, attempt, WebhookCallStatus.Failed, "The webhook was deleted or disabled before the queued call was processed; the call was dropped.");
            await payloads.DeleteBodyAsync(queued, cancellationToken);
            await inbox.CompleteAsync(message, cancellationToken);
            return;
        }

        byte[]? body = await payloads.ReadBodyAsync(queued, cancellationToken);
        if (body is null)
        {
            Log(queued, webhook.Id, attempt, WebhookCallStatus.Failed, $"The body blob '{queued.BlobName}' is missing; the call was moved to the dead-letter queue.");
            await inbox.DeadLetterAsync(message, "The body blob is missing.", cancellationToken);
            return;
        }

        IncomingProcessingOutcome outcome;
        if (registry.FindIncomingProcessor(webhook.ProcessorCodeName) is null)
        {
            outcome = IncomingProcessingOutcome.Failure($"No processor is registered with code name '{webhook.ProcessorCodeName}'.");
        }
        else
        {
            var context = new IncomingWebhookContext(
                webhook.Reference,
                queued.MessageId,
                queued.Timestamp,
                queued.Headers,
                body,
                queued.ContentType,
                webhook.SettingsJson,
                isQueued: true,
                attemptNumber: attempt);
            outcome = await runner.RunAsync(webhook, context, cancellationToken);
        }

        var decision = Decide(outcome, attempt, incoming, Random.Shared.NextDouble());
        string? error = decision.Action == IncomingQueueAction.DeadLetter
            ? $"{outcome.Error} Gave up after {attempt} attempts; the call was moved to the dead-letter queue."
            : outcome.Error;
        Log(queued, webhook.Id, attempt, decision.Status, error, outcome.Result);
        store.UpdateLastCall(webhook.Id, null, decision.Status);

        if (decision.Action == IncomingQueueAction.Complete)
        {
            await payloads.DeleteBodyAsync(queued, cancellationToken);
            await inbox.CompleteAsync(message, cancellationToken);
        }
        else if (decision.Action == IncomingQueueAction.Retry)
        {
            await inbox.AbandonAsync(message, decision.Delay, cancellationToken);
        }
        else
        {
            // The body blob stays for a replay of the dead-lettered message.
            await inbox.DeadLetterAsync(message, error ?? "Processing failed.", cancellationToken);
        }

        // A timed-out processor that ignores its cancellation token keeps this worker slot (MaxConcurrentProcessing)
        // until it ends, so such processors cannot pile up.
        if (outcome.StillRunning is { } stillRunning)
        {
            await stillRunning.WaitAsync(cancellationToken);
        }
    }

    /// <summary>
    /// What to do with the message after a processor run (pure, given the random jitter value).
    /// </summary>
    internal static IncomingQueueDecision Decide(IncomingProcessingOutcome outcome, int attempt, WebhookIncomingOptions options, double random)
    {
        if (outcome.Kind == IncomingProcessingOutcomeKind.Success)
        {
            return new(IncomingQueueAction.Complete, WebhookCallStatus.Succeeded, TimeSpan.Zero);
        }
        if (outcome.Kind == IncomingProcessingOutcomeKind.Rejected)
        {
            return new(IncomingQueueAction.Complete, WebhookCallStatus.Rejected, TimeSpan.Zero);
        }

        // Retry later, failure, timeout
        if (attempt >= options.MaxAttempts)
        {
            return new(IncomingQueueAction.DeadLetter, WebhookCallStatus.Failed, TimeSpan.Zero);
        }

        var delay = outcome.Result?.RetryDelay ?? WebhookBackoff.GetDelay(attempt, options.BackoffBase, options.BackoffMax, random);
        return new(IncomingQueueAction.Retry, WebhookCallStatus.Failed, delay > KenticoLabsWebhooksOptionsValidator.MaxQueueDelay ? KenticoLabsWebhooksOptionsValidator.MaxQueueDelay : delay);
    }

    private void Log(IncomingQueueMessage queued, int webhookId, int attempt, WebhookCallStatus status, string? error, IncomingWebhookResult? result = null) =>
        callLog.Write(new WebhookCallLogEntry
        {
            Direction = WebhookCallDirection.Incoming,
            WebhookId = webhookId,
            WebhookGuid = queued.WebhookGuid,
            Status = status,
            MessageId = queued.MessageId,
            AttemptNumber = attempt,
            HttpStatusCode = result?.StatusCode,
            RequestMethod = "QUEUE",
            ResponseBody = result?.Body is { } body ? Encoding.UTF8.GetBytes(body) : ReadOnlyMemory<byte>.Empty,
            ResponseContentType = result?.ContentType,
            Error = error,
            DurationMs = (int)Math.Min(int.MaxValue, (timeProvider.GetUtcNow() - queued.ReceivedWhen).TotalMilliseconds),
        });
}

internal enum IncomingQueueAction
{
    Complete,
    Retry,
    DeadLetter,
}

internal sealed record IncomingQueueDecision(IncomingQueueAction Action, WebhookCallStatus Status, TimeSpan Delay);

/// <summary>
/// Background worker of queued incoming calls, one per instance (same loop as the outgoing sender). Starts after
/// Xperience is initialized; <see cref="WebhookIncomingOptions.WorkerEnabled"/> turns it off per instance.
/// </summary>
internal sealed class IncomingWebhookWorker(
    IWebhookInbox inbox,
    IncomingWebhookQueueProcessor processor,
    IncomingWebhookEndpointState endpointState,
    IOptionsMonitor<KenticoLabsWebhooksOptions> options,
    IWebhooksEventLogger logger,
    WebhooksRuntimeState runtime) : ApplicationLifecycleBackgroundService
{
    // A message whose handling throws this many times moves to the dead-letter queue.
    private const int MAX_UNEXPECTED_FAILURES = 10;

    protected override async Task ExecuteInternal(CancellationToken stoppingToken)
    {
        await runtime.WaitUntilReadyAsync(stoppingToken);
        if (!endpointState.IsMapped)
        {
            logger.LogWarning(
                "INCOMING_ENDPOINT_NOT_MAPPED",
                "The incoming webhook endpoint is not mapped, so incoming webhooks answer 404. Call app.MapKenticoLabsWebhooks() in Program.cs (see the usage guide).");
        }
        if (!options.CurrentValue.Incoming.WorkerEnabled)
        {
            return;
        }

        var running = new HashSet<Task>();
        while (!stoppingToken.IsCancellationRequested)
        {
            var incoming = options.CurrentValue.Incoming;
            running.RemoveWhere(t => t.IsCompleted);
            int free = incoming.MaxConcurrentProcessing - running.Count;
            if (free <= 0)
            {
                await Task.WhenAny(running);
                continue;
            }

            IReadOnlyList<WebhookQueueMessage> messages;
            try
            {
                messages = await inbox.ReceiveAsync(free, incoming.VisibilityTimeout, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogException("INCOMING_RECEIVE_FAILED", ex, "Could not receive queued incoming calls; retrying.");
                await Delay(incoming.PollInterval * 5, stoppingToken);
                continue;
            }

            if (messages.Count == 0)
            {
                await Delay(incoming.PollInterval, stoppingToken);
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
            logger.LogException("INCOMING_PROCESSING_FAILED", ex, $"Unexpected error handling a queued incoming call (received {message.DequeueCount} times).");
            await GiveBackAsync(message, stoppingToken);
        }
    }

    private async Task GiveBackAsync(WebhookQueueMessage message, CancellationToken stoppingToken)
    {
        try
        {
            if (message.DequeueCount >= MAX_UNEXPECTED_FAILURES)
            {
                await inbox.DeadLetterAsync(message, $"Handling failed {message.DequeueCount} times with unexpected errors (see the event log).", stoppingToken);
            }
            else
            {
                await inbox.AbandonAsync(message, options.CurrentValue.Incoming.BackoffBase, stoppingToken);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogException("INCOMING_RELEASE_FAILED", ex, "Could not release a queued incoming call; it comes back after its visibility timeout.");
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
/// Records whether the application mapped the incoming endpoint (<c>MapKenticoLabsWebhooks</c>).
/// </summary>
internal sealed class IncomingWebhookEndpointState
{
    private volatile bool mapped;

    public bool IsMapped => mapped;

    public void MarkMapped() => mapped = true;
}
