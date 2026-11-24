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
}

/// <summary>
/// Writes call log rows with headers and bodies redacted and truncated (<see cref="KenticoLabsWebhooksOptions.RedactedHeaders"/>,
/// <see cref="KenticoLabsWebhooksOptions.RedactedFields"/>, <see cref="KenticoLabsWebhooksOptions.MaxLoggedBodyBytes"/>).
/// Successful calls keep a summary row (no headers or bodies) unless <see cref="WebhookCallLogEntry.IncludeDetails"/> says otherwise.
/// Never throws: a failure is written to the event log.
/// </summary>
internal interface IWebhookCallLogWriter
{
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
            info.CallLogRequestUrl = url.Length > 2000 ? url[..2000] : url;
        }
        if (!string.IsNullOrEmpty(entry.Error))
        {
            info.CallLogError = entry.Error.Length > MAX_ERROR_LENGTH ? entry.Error[..MAX_ERROR_LENGTH] : entry.Error;
        }

        if (details)
        {
            SetIfNotNull(info, nameof(CallLogInfo.CallLogRequestHeaders), redactor.RedactHeaders(entry.RequestHeaders));
            SetIfNotNull(info, nameof(CallLogInfo.CallLogRequestBody), redactor.RedactBody(entry.RequestBody, entry.RequestContentType));
            SetIfNotNull(info, nameof(CallLogInfo.CallLogResponseHeaders), redactor.RedactHeaders(entry.ResponseHeaders));
            SetIfNotNull(info, nameof(CallLogInfo.CallLogResponseBody), redactor.RedactBody(entry.ResponseBody, entry.ResponseContentType));
        }

        return info;
    }

    private static void SetIfNotNull(CallLogInfo info, string column, string? value)
    {
        if (value is not null)
        {
            info.SetValue(column, value);
        }
    }
}
