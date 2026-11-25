using CMS.DataEngine;

using Kentico.Xperience.Labs.Webhooks.Admin.Data;

using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Logging;

/// <summary>
/// One call for the call log: an outgoing attempt or an incoming request.
/// </summary>
internal sealed record WebhookCallLogEntry
{
    public required WebhookCallDirection Direction { get; init; }

    public required int WebhookId { get; init; }

    public required Guid WebhookGuid { get; init; }

    public required WebhookCallStatus Status { get; init; }

    public int? DeliveryId { get; init; }

    public string? MessageId { get; init; }

    public int? AttemptNumber { get; init; }

    public int? HttpStatusCode { get; init; }

    public int? DurationMs { get; init; }

    public string? RequestMethod { get; init; }

    public string? RequestUrl { get; init; }

    public IEnumerable<KeyValuePair<string, string>>? RequestHeaders { get; init; }

    public ReadOnlyMemory<byte> RequestBody { get; init; }

    public string? RequestContentType { get; init; }

    public IEnumerable<KeyValuePair<string, string>>? ResponseHeaders { get; init; }

    public ReadOnlyMemory<byte> ResponseBody { get; init; }

    public string? ResponseContentType { get; init; }

    public string? Error { get; init; }

    /// <summary>
    /// Keep headers and bodies. Default: only for calls that did not succeed (successful calls keep a summary row).
    /// </summary>
    public bool? IncludeDetails { get; init; }

    /// <summary>
    /// Existing row to complete instead of inserting a new one (the claim row of an incoming call). Its GUID and
    /// creation time are kept; every other column is replaced.
    /// </summary>
    public int? CallLogId { get; init; }
}

/// <summary>
/// Writes call log rows through <c>IInfoProvider&lt;CallLogInfo&gt;.Set</c>, so <c>CallLogInfo.TYPEINFO.Events.Insert.Before</c>
/// and <c>Update.Before</c> handlers can change or clear stored data (an incoming call with a message ID completes its claim
/// row, inserted by direct SQL with no headers or body, through an update). Headers are redacted (<see cref="WebhookCallLogRedactor.AlwaysRedactedHeaders"/>),
/// URL query values masked (<see cref="WebhookCallLogRedactor.MaskUrl"/>), and bodies truncated
/// (<see cref="KenticoLabsWebhooksOptions.MaxLoggedBodyBytes"/>). Successful calls keep a summary row (no headers or bodies)
/// unless <see cref="WebhookCallLogEntry.IncludeDetails"/> says otherwise. Never throws: a failure is written to the event log.
/// </summary>
internal interface IWebhookCallLogWriter
{
    /// <summary>
    /// Writes the row and returns its ID; 0 when the row could not be written.
    /// </summary>
    public int Write(WebhookCallLogEntry entry);
}

internal sealed class WebhookCallLogWriter(
    IInfoProvider<CallLogInfo> provider,
    IOptionsMonitor<KenticoLabsWebhooksOptions> options,
    IWebhooksEventLogger logger,
    TimeProvider timeProvider) : IWebhookCallLogWriter
{
    private const int MAX_ERROR_LENGTH = 4000;

    public int Write(WebhookCallLogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        try
        {
            var info = Build(entry, WebhookCallLogRedactor.FromOptions(options.CurrentValue), timeProvider.GetLocalNow().DateTime);
            if (entry.CallLogId is > 0 and int id && provider.Get(id) is { } existing)
            {
                CopyTo(info, existing);
                provider.Set(existing);

                return existing.CallLogID;
            }
            provider.Set(info);

            return info.CallLogID;
        }
        catch (Exception ex)
        {
            logger.LogException("CALL_LOG_FAILED", ex, $"Could not write the call log row of {entry.Direction} webhook {entry.WebhookId}.");

            return 0;
        }
    }

    internal static CallLogInfo Build(WebhookCallLogEntry entry, WebhookCallLogRedactor redactor, DateTime now)
    {
        bool details = entry.IncludeDetails ?? (entry.Status != WebhookCallStatus.Succeeded);

        var info = new CallLogInfo
        {
            CallLogGUID = Guid.NewGuid(),
            CallLogDirection = entry.Direction.ToString(),
            CallLogWebhookID = entry.WebhookId,
            CallLogWebhookGUID = entry.WebhookGuid,
            CallLogStatus = entry.Status.ToString(),
            CallLogCreatedWhen = now,
        };

        if (entry.DeliveryId is { } deliveryId)
        {
            info.CallLogDeliveryID = deliveryId;
        }
        if (entry.MessageId is { } messageId)
        {
            info.CallLogMessageID = messageId;
        }
        if (entry.AttemptNumber is { } attempt)
        {
            info.CallLogAttemptNumber = attempt;
        }
        if (entry.HttpStatusCode is { } status)
        {
            info.CallLogHttpStatusCode = status;
        }
        if (entry.DurationMs is { } duration)
        {
            info.CallLogDurationMs = duration;
        }
        if (entry.RequestMethod is { } method)
        {
            info.CallLogRequestMethod = method;
        }
        if (entry.RequestUrl is { } url)
        {
            info.CallLogRequestUrl = StoredUrl(url);
        }
        if (!string.IsNullOrEmpty(entry.Error))
        {
            info.CallLogError = entry.Error.Length > MAX_ERROR_LENGTH ? entry.Error[..MAX_ERROR_LENGTH] : entry.Error;
        }

        if (details)
        {
            SetIfNotNull(info, nameof(CallLogInfo.CallLogRequestHeaders), WebhookCallLogRedactor.RedactHeaders(entry.RequestHeaders));
            SetIfNotNull(info, nameof(CallLogInfo.CallLogRequestBody), redactor.RedactBody(entry.RequestBody, entry.RequestContentType));
            SetIfNotNull(info, nameof(CallLogInfo.CallLogResponseHeaders), WebhookCallLogRedactor.RedactHeaders(entry.ResponseHeaders));
            SetIfNotNull(info, nameof(CallLogInfo.CallLogResponseBody), redactor.RedactBody(entry.ResponseBody, entry.ResponseContentType));
        }

        return info;
    }

    /// <summary>
    /// URL as stored: query values masked, at most 2000 characters.
    /// </summary>
    internal static string StoredUrl(string url)
    {
        string masked = WebhookCallLogRedactor.MaskUrl(url);

        return masked.Length > 2000 ? masked[..2000] : masked;
    }

    internal static void CopyTo(CallLogInfo source, CallLogInfo target)
    {
        var columns = source.ColumnNames
            .Where(c => c is not (nameof(CallLogInfo.CallLogID) or nameof(CallLogInfo.CallLogGUID) or nameof(CallLogInfo.CallLogCreatedWhen)));
        foreach (string column in columns)
        {
            target.SetValue(column, source.GetValue(column));
        }
    }

    private static void SetIfNotNull(CallLogInfo info, string column, string? value)
    {
        if (value is not null)
        {
            info.SetValue(column, value);
        }
    }
}
