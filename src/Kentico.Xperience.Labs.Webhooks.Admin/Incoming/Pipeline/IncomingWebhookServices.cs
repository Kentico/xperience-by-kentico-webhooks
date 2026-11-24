using System.Collections.Concurrent;
using System.Threading.RateLimiting;

using Kentico.Xperience.Labs.Webhooks.Admin.Components;
using Kentico.Xperience.Labs.Webhooks.Admin.Data;
using Kentico.Xperience.Labs.Webhooks.Admin.Logging;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Incoming.Pipeline;

/// <summary>
/// Per-webhook rate limit (requests per minute). Per instance: in a web farm each instance has its own budget.
/// </summary>
internal interface IIncomingWebhookRateLimiter
{
    /// <summary>
    /// Takes one permit; <see langword="false"/> with the time until the next permit when the limit is reached.
    /// </summary>
    public bool TryAcquire(Guid webhookGuid, int permitsPerMinute, out TimeSpan? retryAfter);
}

/// <summary>
/// ASP.NET Core rate limiter (<see cref="PartitionedRateLimiter"/>), one fixed one-minute window per webhook GUID and limit.
/// </summary>
internal sealed class IncomingWebhookRateLimiter : IIncomingWebhookRateLimiter, IDisposable
{
    private static readonly TimeSpan window = TimeSpan.FromMinutes(1);

    private readonly PartitionedRateLimiter<(Guid Webhook, int Limit)> limiter = PartitionedRateLimiter.Create<(Guid Webhook, int Limit), (Guid Webhook, int Limit)>(
        key => RateLimitPartition.GetFixedWindowLimiter(key, k => new FixedWindowRateLimiterOptions
        {
            PermitLimit = k.Limit,
            Window = window,
            QueueLimit = 0,
            AutoReplenishment = true,
        }));

    public bool TryAcquire(Guid webhookGuid, int permitsPerMinute, out TimeSpan? retryAfter)
    {
        using var lease = limiter.AttemptAcquire((webhookGuid, Math.Max(1, permitsPerMinute)));
        if (lease.IsAcquired)
        {
            retryAfter = null;
            return true;
        }

        retryAfter = lease.TryGetMetadata(MetadataName.RetryAfter, out var after) ? after : window;
        return false;
    }

    public void Dispose() => limiter.Dispose();
}

/// <summary>
/// Call log lookups and runtime state of incoming webhooks (direct SQL: no CI/CD writes, no change history, no cache flush).
/// </summary>
internal interface IIncomingWebhookStore
{
    /// <summary>
    /// Whether a call with the message ID was already accepted (a Succeeded call log row exists).
    /// </summary>
    public bool IsAccepted(int webhookId, string messageId);

    /// <summary>
    /// Sets <c>LastCallWhen</c> (when given) and <c>LastCallStatus</c>.
    /// </summary>
    public void UpdateLastCall(int webhookId, DateTime? when, WebhookCallStatus status);
}

internal sealed class IncomingWebhookStore(IWebhooksEventLogger logger) : IIncomingWebhookStore
{
    public const string INCOMING_WEBHOOK_TABLE = "KenticoLabsWebhooks_IncomingWebhook";
    public const string CALL_LOG_TABLE = "KenticoLabsWebhooks_CallLog";

    // Uses index (CallLogDirection, CallLogWebhookID, CallLogMessageID).
    internal const string IS_ACCEPTED_SQL =
        $"SELECT TOP (1) 1 FROM [{CALL_LOG_TABLE}] WHERE [CallLogDirection] = @Direction AND [CallLogWebhookID] = @WebhookID AND [CallLogMessageID] = @MessageID AND [CallLogStatus] = @Status";

    internal const string UPDATE_LAST_CALL_SQL =
        $"UPDATE [{INCOMING_WEBHOOK_TABLE}] SET [IncomingWebhookLastCallWhen] = COALESCE(@When, [IncomingWebhookLastCallWhen]), [IncomingWebhookLastCallStatus] = @Status WHERE [IncomingWebhookID] = @WebhookID";

    public bool IsAccepted(int webhookId, string messageId)
    {
        var rows = WebhookSql.Query(IS_ACCEPTED_SQL, new SqlParameters()
            .Set("Direction", nameof(WebhookCallDirection.Incoming))
            .Set("WebhookID", webhookId)
            .Set("MessageID", messageId)
            .Set("Status", nameof(WebhookCallStatus.Succeeded)));

        return rows.Rows.Count > 0;
    }

    public void UpdateLastCall(int webhookId, DateTime? when, WebhookCallStatus status)
    {
        try
        {
            WebhookSql.Execute(UPDATE_LAST_CALL_SQL, new SqlParameters()
                .Set("When", when)
                .Set("Status", status.ToString())
                .Set("WebhookID", webhookId));
        }
        catch (Exception ex)
        {
            logger.LogException("LAST_CALL_UPDATE_FAILED", ex, $"Could not update the last call of incoming webhook {webhookId}.");
        }
    }
}

/// <summary>
/// Message IDs being handled on this instance, so a concurrent duplicate does not run the processor twice.
/// </summary>
internal sealed class IncomingWebhookInFlight
{
    private readonly ConcurrentDictionary<(int, string), byte> active = new();

    public bool TryStart(int webhookId, string messageId) => active.TryAdd((webhookId, messageId), 0);

    public void Finish(int webhookId, string messageId) => active.TryRemove((webhookId, messageId), out _);
}

/// <summary>
/// Runs the webhook's processor in a DI scope with the configured timeout.
/// </summary>
internal interface IIncomingWebhookProcessorRunner
{
    /// <summary>
    /// Runs the processor. Exceptions and timeouts become failed outcomes; cancellation of
    /// <paramref name="cancellationToken"/> (shutdown, aborted request) is rethrown.
    /// </summary>
    public Task<IncomingProcessingOutcome> RunAsync(IncomingWebhookDefinition webhook, IncomingWebhookContext context, CancellationToken cancellationToken);
}

internal sealed class IncomingWebhookProcessorRunner(
    IServiceScopeFactory scopes,
    IWebhookComponentRegistry registry,
    IOptionsMonitor<KenticoLabsWebhooksOptions> options,
    IWebhooksEventLogger logger) : IIncomingWebhookProcessorRunner
{
    public async Task<IncomingProcessingOutcome> RunAsync(IncomingWebhookDefinition webhook, IncomingWebhookContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(webhook);
        ArgumentNullException.ThrowIfNull(context);

        var timeout = options.CurrentValue.Incoming.ProcessorTimeout;
        using var timeoutSource = new CancellationTokenSource(timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutSource.Token);

        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var processor = registry.CreateIncomingProcessor(webhook.ProcessorCodeName, scope.ServiceProvider);

            // WaitAsync: a processor that ignores the token still ends the wait at the timeout.
            var result = await processor.ProcessAsync(context, linked.Token).WaitAsync(linked.Token);

            return result is null
                ? IncomingProcessingOutcome.Failure("The processor returned no result.")
                : IncomingProcessingOutcome.FromResult(result);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException) when (timeoutSource.IsCancellationRequested)
        {
            logger.LogWarning("PROCESSOR_TIMEOUT", $"Processor '{webhook.ProcessorCodeName}' of incoming webhook '{webhook.CodeName}' did not finish message '{context.MessageId}' within {timeout}.");
            return IncomingProcessingOutcome.Timeout(timeout);
        }
        catch (Exception ex)
        {
            logger.LogException("PROCESSOR_FAILED", ex, $"Processor '{webhook.ProcessorCodeName}' of incoming webhook '{webhook.CodeName}' failed for message '{context.MessageId}'.");
            return IncomingProcessingOutcome.Failure($"{ex.GetType().Name}: {ex.Message}");
        }
    }
}
