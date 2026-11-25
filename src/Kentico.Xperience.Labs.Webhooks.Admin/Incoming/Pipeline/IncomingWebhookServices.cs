using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;

using Kentico.Xperience.Labs.Webhooks.Admin.Components;
using Kentico.Xperience.Labs.Webhooks.Admin.Data;
using Kentico.Xperience.Labs.Webhooks.Admin.Logging;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Incoming.Pipeline;

/// <summary>
/// Per-webhook rate limit (requests per minute) of authenticated calls. Per instance: in a web farm each instance has its own budget.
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
/// A permit of <see cref="IIncomingClientRateLimiter"/>: the client key and the window it was counted in.
/// </summary>
internal readonly record struct IncomingClientPermit(string Key, long Window);

/// <summary>
/// Per-client-address limit of calls that are not authenticated yet (before the body is read and the signature checked).
/// A permit is given back when the call authenticates, so the budget is used by failed and in-progress calls only.
/// Per instance.
/// </summary>
internal interface IIncomingClientRateLimiter
{
    /// <summary>
    /// Counts one call of the client; <see langword="false"/> with the time until the window ends when the limit is reached.
    /// </summary>
    public bool TryAcquire(IPAddress? address, int permitsPerMinute, out IncomingClientPermit permit, out TimeSpan? retryAfter);

    /// <summary>
    /// Gives a permit back (the call authenticated). No effect once its window has ended.
    /// </summary>
    public void Release(IncomingClientPermit permit);
}

/// <summary>
/// Fixed one-minute windows per client address (IPv6: per /64, since one host usually controls a whole /64).
/// Idle clients are removed once a minute.
/// </summary>
internal sealed class IncomingClientRateLimiter(TimeProvider timeProvider) : IIncomingClientRateLimiter
{
    private static readonly long windowTicks = TimeSpan.FromMinutes(1).Ticks;

    private readonly ConcurrentDictionary<string, Counter> counters = new(StringComparer.Ordinal);
    private long lastSweepWindow;

    public bool TryAcquire(IPAddress? address, int permitsPerMinute, out IncomingClientPermit permit, out TimeSpan? retryAfter)
    {
        long now = timeProvider.GetUtcNow().UtcTicks;
        long current = now / windowTicks;
        Sweep(current);

        string key = ClientKey(address);
        var counter = counters.GetOrAdd(key, _ => new Counter());
        lock (counter)
        {
            if (counter.Window != current)
            {
                counter.Window = current;
                counter.Count = 0;
            }
            if (counter.Count >= Math.Max(1, permitsPerMinute))
            {
                permit = default;
                retryAfter = TimeSpan.FromTicks(((current + 1) * windowTicks) - now);
                return false;
            }
            counter.Count++;
        }

        permit = new IncomingClientPermit(key, current);
        retryAfter = null;
        return true;
    }

    public void Release(IncomingClientPermit permit)
    {
        if (permit.Key is null || !counters.TryGetValue(permit.Key, out var counter))
        {
            return;
        }

        lock (counter)
        {
            if (counter.Window == permit.Window && counter.Count > 0)
            {
                counter.Count--;
            }
        }
    }

    /// <summary>
    /// The limiter key of a client address: IPv4 (also when mapped to IPv6) as is, IPv6 by its /64 prefix.
    /// </summary>
    internal static string ClientKey(IPAddress? address)
    {
        if (address is null)
        {
            return "-";
        }
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }
        if (address.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return address.ToString();
        }

        byte[] bytes = address.GetAddressBytes();
        return Convert.ToHexStringLower(bytes, 0, 8) + "/64";
    }

    private void Sweep(long current)
    {
        long last = Interlocked.Read(ref lastSweepWindow);
        if (last >= current || Interlocked.CompareExchange(ref lastSweepWindow, current, last) != last)
        {
            return;
        }

        foreach (var entry in counters)
        {
            bool idle;
            lock (entry.Value)
            {
                idle = entry.Value.Window < current;
            }
            if (idle)
            {
                counters.TryRemove(entry);
            }
        }
    }

    private sealed class Counter
    {
        public long Window { get; set; }

        public int Count { get; set; }
    }
}

/// <summary>
/// Limits call log rows of calls rejected before authentication (disabled webhook, IP allowlist, authentication, size,
/// client rate limit): at most one row per webhook and reason per <see cref="Interval"/> on this instance. The next row
/// says how many calls were left out. Anyone who knows a webhook URL can send such calls, so they must not fill the call log.
/// </summary>
internal sealed class IncomingRejectLogThrottle(TimeProvider timeProvider)
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    private readonly ConcurrentDictionary<(int WebhookId, string Reason), Entry> entries = new();

    /// <summary>
    /// Whether to write a row for this rejection now; <paramref name="suppressed"/> is the number of rejections with the
    /// same reason not logged since the previous row.
    /// </summary>
    public bool ShouldLog(int webhookId, string reason, out int suppressed)
    {
        var now = timeProvider.GetUtcNow();
        var entry = entries.GetOrAdd((webhookId, reason), _ => new Entry());
        lock (entry)
        {
            if (entry.LoggedWhen is { } last && now - last < Interval)
            {
                entry.Suppressed++;
                suppressed = 0;
                return false;
            }

            suppressed = entry.Suppressed;
            entry.Suppressed = 0;
            entry.LoggedWhen = now;
            return true;
        }
    }

    private sealed class Entry
    {
        public DateTimeOffset? LoggedWhen { get; set; }

        public int Suppressed { get; set; }
    }
}

/// <summary>
/// Outcome of <see cref="IIncomingWebhookStore.TryClaim"/>.
/// </summary>
internal enum IncomingClaimResult
{
    /// <summary>
    /// This call holds the message ID; its call log row is <see cref="IncomingClaim.CallLogId"/>.
    /// </summary>
    Claimed,

    /// <summary>
    /// Another call with the message ID is being handled.
    /// </summary>
    InProgress,

    /// <summary>
    /// A call with the message ID was already accepted.
    /// </summary>
    Accepted,
}

internal readonly record struct IncomingClaim(IncomingClaimResult Result, int CallLogId);

/// <summary>
/// Duplicate claims, call log lookups, and runtime state of incoming webhooks (direct SQL: no CI/CD writes, no change history, no cache flush).
/// </summary>
internal interface IIncomingWebhookStore
{
    /// <summary>
    /// Claims the message ID atomically (across instances): inserts the call's call log row with status
    /// <see cref="WebhookCallStatus.Processing"/>, unless a row of the message ID is being handled or was accepted
    /// (unique filtered index <see cref="WebhooksModuleInstaller.INCOMING_CLAIM_INDEX"/>). A claim older than
    /// <paramref name="staleBefore"/> is from an instance that stopped mid-call; it is marked failed and claimed again.
    /// The claim ends when the row gets another status: Succeeded keeps the message ID taken, any other status frees it.
    /// </summary>
    public IncomingClaim TryClaim(IncomingWebhookDefinition webhook, string messageId, string? requestUrl, DateTime now, DateTime staleBefore);

    /// <summary>
    /// Sets the final status of a claim row when the full call log row could not be written.
    /// </summary>
    public void FinishClaim(int callLogId, WebhookCallStatus status);

    /// <summary>
    /// Sets <c>LastCallWhen</c> (when given) and <c>LastCallStatus</c>.
    /// </summary>
    public void UpdateLastCall(int webhookId, DateTime? when, WebhookCallStatus status);
}

internal sealed class IncomingWebhookStore(IWebhooksEventLogger logger) : IIncomingWebhookStore
{
    public const string INCOMING_WEBHOOK_TABLE = "KenticoLabsWebhooks_IncomingWebhook";
    public const string CALL_LOG_TABLE = "KenticoLabsWebhooks_CallLog";

    /// <summary>
    /// Request method of endpoint rows; part of the claim index filter (queued processing rows use <c>QUEUE</c>).
    /// </summary>
    public const string CLAIM_METHOD = "POST";

    internal const string STALE_CLAIM_ERROR = "The call was not finished: the instance handling it stopped. The message ID was released.";

    private const string CLAIM_ROW =
        "[CallLogDirection] = @Direction AND [CallLogRequestMethod] = @Method AND [CallLogWebhookID] = @WebhookID AND [CallLogMessageID] = @MessageID";

    // The pre-check answers the common duplicate without an error; the unique index decides races (2601/2627).
    internal const string CLAIM_SQL = $"""
        SET NOCOUNT ON;
        UPDATE [{CALL_LOG_TABLE}] SET [CallLogStatus] = @Failed, [CallLogError] = @StaleError
            WHERE {CLAIM_ROW} AND [CallLogStatus] = @Processing AND [CallLogCreatedWhen] < @StaleBefore;
        DECLARE @Existing nvarchar(20) = (SELECT TOP (1) [CallLogStatus] FROM [{CALL_LOG_TABLE}]
            WHERE {CLAIM_ROW} AND [CallLogStatus] IN (@Processing, @Succeeded)
            ORDER BY CASE WHEN [CallLogStatus] = @Succeeded THEN 0 ELSE 1 END);
        IF @Existing IS NOT NULL
            SELECT 0 AS [CallLogID], @Existing AS [Existing];
        ELSE
        BEGIN
            BEGIN TRY
                INSERT INTO [{CALL_LOG_TABLE}] ([CallLogGUID], [CallLogDirection], [CallLogWebhookID], [CallLogWebhookGUID], [CallLogMessageID], [CallLogStatus], [CallLogRequestMethod], [CallLogRequestUrl], [CallLogCreatedWhen])
                    VALUES (NEWID(), @Direction, @WebhookID, @WebhookGUID, @MessageID, @Processing, @Method, @Url, @Now);
                SELECT CAST(SCOPE_IDENTITY() AS int) AS [CallLogID], CAST(NULL AS nvarchar(20)) AS [Existing];
            END TRY
            BEGIN CATCH
                IF ERROR_NUMBER() NOT IN (2601, 2627) THROW;
                SELECT 0 AS [CallLogID], @Processing AS [Existing];
            END CATCH
        END
        """;

    internal const string FINISH_CLAIM_SQL =
        $"UPDATE [{CALL_LOG_TABLE}] SET [CallLogStatus] = @Status WHERE [CallLogID] = @CallLogID AND [CallLogStatus] = @Processing";

    internal const string UPDATE_LAST_CALL_SQL =
        $"UPDATE [{INCOMING_WEBHOOK_TABLE}] SET [IncomingWebhookLastCallWhen] = COALESCE(@When, [IncomingWebhookLastCallWhen]), [IncomingWebhookLastCallStatus] = @Status WHERE [IncomingWebhookID] = @WebhookID";

    public IncomingClaim TryClaim(IncomingWebhookDefinition webhook, string messageId, string? requestUrl, DateTime now, DateTime staleBefore)
    {
        ArgumentNullException.ThrowIfNull(webhook);

        var rows = WebhookSql.Query(CLAIM_SQL, new SqlParameters()
            .Set("Direction", nameof(WebhookCallDirection.Incoming))
            .Set("Method", CLAIM_METHOD)
            .Set("WebhookID", webhook.Id)
            .Set("WebhookGUID", webhook.Guid)
            .Set("MessageID", messageId)
            .Set("Url", requestUrl is { Length: > 2000 } ? requestUrl[..2000] : requestUrl)
            .Set("Now", now)
            .Set("StaleBefore", staleBefore)
            .Set("Processing", nameof(WebhookCallStatus.Processing))
            .Set("Succeeded", nameof(WebhookCallStatus.Succeeded))
            .Set("Failed", nameof(WebhookCallStatus.Failed))
            .Set("StaleError", STALE_CLAIM_ERROR));

        if (rows.Rows.Count == 0)
        {
            throw new InvalidOperationException("The duplicate claim query returned no result.");
        }

        var row = rows.Rows[0];
        int id = WebhookSql.GetInt(row, "CallLogID");
        if (id > 0)
        {
            return new IncomingClaim(IncomingClaimResult.Claimed, id);
        }

        return WebhookSql.GetString(row, "Existing") == nameof(WebhookCallStatus.Succeeded)
            ? new IncomingClaim(IncomingClaimResult.Accepted, 0)
            : new IncomingClaim(IncomingClaimResult.InProgress, 0);
    }

    public void FinishClaim(int callLogId, WebhookCallStatus status)
    {
        try
        {
            WebhookSql.Execute(FINISH_CLAIM_SQL, new SqlParameters()
                .Set("Status", status.ToString())
                .Set("CallLogID", callLogId)
                .Set("Processing", nameof(WebhookCallStatus.Processing)));
        }
        catch (Exception ex)
        {
            logger.LogException("CLAIM_FINISH_FAILED", ex, $"Could not finish the duplicate claim of call log row {callLogId}; it is released after the processor timeout.");
        }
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
/// Message IDs being handled on this instance, so a concurrent duplicate does not run the processor twice (checked
/// before the database claim, and held until a timed-out processor actually ends).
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
    /// <paramref name="cancellationToken"/> (shutdown, aborted request) is rethrown. When the processor ignores the
    /// cancellation and is still running, the outcome's <see cref="IncomingProcessingOutcome.StillRunning"/> (or the
    /// thrown <see cref="IncomingProcessorAbortedException"/>) completes when it ends; its DI scope lives until then.
    /// </summary>
    public Task<IncomingProcessingOutcome> RunAsync(IncomingWebhookDefinition webhook, IncomingWebhookContext context, CancellationToken cancellationToken);
}

/// <summary>
/// The call was cancelled (shutdown, aborted request) while its processor kept running.
/// </summary>
internal sealed class IncomingProcessorAbortedException : OperationCanceledException
{
    public IncomingProcessorAbortedException(Task stillRunning, OperationCanceledException inner)
        : base(inner?.Message, inner, inner?.CancellationToken ?? CancellationToken.None) =>
        StillRunning = stillRunning;

    /// <summary>
    /// Completes when the processor ends and its DI scope is disposed.
    /// </summary>
    public Task StillRunning { get; }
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
        var run = new ProcessorRun(scopes.CreateAsyncScope(), timeout, cancellationToken);
        Task? stillRunning = null;
        try
        {
            var outcome = await ExecuteAsync(run, webhook, context, timeout, cancellationToken);
            stillRunning = run.ReleaseWhenFinished();

            return stillRunning is null ? outcome : outcome with { StillRunning = stillRunning };
        }
        catch (OperationCanceledException ex) when (cancellationToken.IsCancellationRequested)
        {
            stillRunning = run.ReleaseWhenFinished();
            if (stillRunning is null)
            {
                throw;
            }

            throw new IncomingProcessorAbortedException(stillRunning, ex);
        }
        finally
        {
            // A processor still running keeps its scope until it ends (ReleaseWhenFinished disposes it then).
            if (stillRunning is null)
            {
                await run.DisposeAsync();
            }
        }
    }

    private async Task<IncomingProcessingOutcome> ExecuteAsync(ProcessorRun run, IncomingWebhookDefinition webhook, IncomingWebhookContext context, TimeSpan timeout, CancellationToken cancellationToken)
    {
        try
        {
            var processor = registry.CreateIncomingProcessor(webhook.ProcessorCodeName, run.Scope.ServiceProvider);
            run.Processing = processor.ProcessAsync(context, run.Token);

            // WaitAsync: a processor that ignores the token still ends the wait at the timeout.
            var result = await run.Processing.WaitAsync(run.Token);

            return result is null
                ? IncomingProcessingOutcome.Failure("The processor returned no result.")
                : IncomingProcessingOutcome.FromResult(result);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException) when (run.TimedOut)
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

    /// <summary>
    /// One processor run: its DI scope, the timeout, and the processor task.
    /// </summary>
    private sealed class ProcessorRun : IAsyncDisposable
    {
        private readonly CancellationTokenSource timeoutSource;
        private readonly CancellationTokenSource linked;

        public ProcessorRun(AsyncServiceScope scope, TimeSpan timeout, CancellationToken cancellationToken)
        {
            Scope = scope;
            timeoutSource = new CancellationTokenSource(timeout);
            linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutSource.Token);
        }

        public AsyncServiceScope Scope { get; }

        public CancellationToken Token => linked.Token;

        public bool TimedOut => timeoutSource.IsCancellationRequested;

        public Task<IncomingWebhookResult>? Processing { get; set; }

        /// <summary>
        /// <see langword="null"/> when the processor is not running (dispose now); otherwise a task that waits for it
        /// to end and then disposes the run.
        /// </summary>
        public Task? ReleaseWhenFinished() => Processing is { IsCompleted: false } processing ? DisposeAfterAsync(processing) : null;

        public async ValueTask DisposeAsync()
        {
            await Scope.DisposeAsync();
            linked.Dispose();
            timeoutSource.Dispose();
        }

        private async Task DisposeAfterAsync(Task processing)
        {
            try
            {
                await processing.ConfigureAwait(false);
            }
            catch
            {
                // The outcome (timeout or cancellation) was already reported.
            }

            try
            {
                await DisposeAsync().ConfigureAwait(false);
            }
            catch
            {
                // Nobody observes this task's failure; a scope that fails to dispose is not worth more than the processor's own log.
            }
        }
    }
}
