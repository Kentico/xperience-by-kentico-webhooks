using System.Globalization;
using System.Text.Json;

using CMS.DataEngine;
using CMS.Membership;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Labs.Webhooks.Admin.Data;
using Kentico.Xperience.Labs.Webhooks.Admin.Operations;
using Kentico.Xperience.Labs.Webhooks.Admin.Outgoing;
using Kentico.Xperience.Labs.Webhooks.Admin.Outgoing.Delivery;
using Kentico.Xperience.Labs.Webhooks.Admin.UIPages.CallLog;
using Kentico.Xperience.Labs.Webhooks.Admin.UIPages.Incoming;
using Kentico.Xperience.Labs.Webhooks.Admin.UIPages.Outgoing;

[assembly: UIPage(typeof(CallLogListingPage), PageParameterConstants.PARAMETERIZED_SLUG, typeof(CallLogDetailPage), "Call", CallLogDetailPageBase.TEMPLATE_NAME, UIPageOrder.NoOrder)]
[assembly: UIPage(typeof(OutgoingWebhookCallLogPage), PageParameterConstants.PARAMETERIZED_SLUG, typeof(OutgoingWebhookCallLogDetailPage), "Call", CallLogDetailPageBase.TEMPLATE_NAME, UIPageOrder.NoOrder)]
[assembly: UIPage(typeof(IncomingWebhookCallLogPage), PageParameterConstants.PARAMETERIZED_SLUG, typeof(IncomingWebhookCallLogDetailPage), "Call", CallLogDetailPageBase.TEMPLATE_NAME, UIPageOrder.NoOrder)]

namespace Kentico.Xperience.Labs.Webhooks.Admin.UIPages.CallLog;

/// <summary>
/// One call: status, timing, attempt, error, and the redacted request and response. Outgoing calls offer replay and
/// skip of their delivery; dead-lettered queued incoming calls offer replay. Actions need <see cref="WebhooksPermissions.REPLAY"/>.
/// </summary>
[UIEvaluatePermission(SystemPermissions.VIEW)]
internal abstract class CallLogDetailPageBase(
    IInfoProvider<CallLogInfo> callLogProvider,
    WebhookCallLogNames names,
    WebhookDeliveryStore deliveryStore,
    IWebhookDeliveryService deliveryService,
    WebhookDeadLetterService deadLetters,
    IUIPermissionEvaluator permissionEvaluator) : Page<CallLogDetailClientProperties>
{
    public const string TEMPLATE_NAME = "@kentico/xperience-labs-webhooks-admin/CallLogDetail";

    /// <summary>
    /// ID of the call log row (page parameter).
    /// </summary>
    protected abstract int CallLogId { get; }

    /// <summary>
    /// Webhook the call must belong to (webhook tabs); <see langword="null"/> for the application-level call log.
    /// </summary>
    protected virtual (WebhookCallDirection Direction, int WebhookId)? RequiredWebhook => null;

    public override async Task<CallLogDetailClientProperties> ConfigureTemplateProperties(CallLogDetailClientProperties properties)
    {
        properties.CanReplay = (await permissionEvaluator.Evaluate(WebhooksPermissions.REPLAY)).Succeeded;

        var info = await LoadAsync(CancellationToken.None);
        if (info is null)
        {
            return properties;
        }

        properties.Call = await CallLogDetailMapper.ToCallAsync(info, names);
        properties.Delivery = LoadDelivery(info);
        properties.IncomingReplayAvailable = CallLogDetailMapper.IsDeadLetteredIncoming(info.CallLogDirection, info.CallLogStatus, info.CallLogError) && deadLetters.IsAvailable;

        return properties;
    }

    /// <summary>
    /// Sends the call's delivery again (outgoing), or queues the dead-lettered incoming call again.
    /// </summary>
    [PageCommand(CommandName = "REPLAY", Permission = WebhooksPermissions.REPLAY)]
    public async Task<ICommandResponse<CallLogActionResult>> Replay(CancellationToken cancellationToken)
    {
        var info = await LoadAsync(cancellationToken);
        if (info is null)
        {
            return ResponseFrom(new CallLogActionResult(false, null)).AddErrorMessage("The call no longer exists.");
        }

        if (info.CallLogDirection == nameof(WebhookCallDirection.Incoming))
        {
            int replayed = await deadLetters.ReplayIncomingAsync(info.CallLogWebhookGUID, info.CallLogMessageID, cancellationToken);
            return replayed > 0
                ? ResponseFrom(new CallLogActionResult(true, null)).AddSuccessMessage("The call was queued again. Its new attempts appear in the call log.")
                : ResponseFrom(new CallLogActionResult(false, null)).AddWarningMessage("The call is not in the dead-letter queue (already replayed, or removed by the retention).");
        }

        if (info.CallLogDeliveryID <= 0)
        {
            return ResponseFrom(new CallLogActionResult(false, null)).AddErrorMessage("This call has no delivery (it was sent from the test console).");
        }

        var result = await deliveryService.ReplayAsync(info.CallLogDeliveryID, cancellationToken);
        var response = ResponseFrom(new CallLogActionResult(result.Success, LoadDelivery(info)));
        return result.Success ? response.AddSuccessMessage(result.Message) : response.AddErrorMessage(result.Message);
    }

    /// <summary>
    /// Skips the call's delivery so newer deliveries can go (unblocks the webhook when it blocked it).
    /// </summary>
    [PageCommand(CommandName = "SKIP", Permission = WebhooksPermissions.REPLAY)]
    public async Task<ICommandResponse<CallLogActionResult>> Skip(CancellationToken cancellationToken)
    {
        var info = await LoadAsync(cancellationToken);
        if (info is null || info.CallLogDeliveryID <= 0)
        {
            return ResponseFrom(new CallLogActionResult(false, null)).AddErrorMessage("This call has no delivery to skip.");
        }

        var result = await deliveryService.SkipAsync(info.CallLogDeliveryID, cancellationToken);
        var response = ResponseFrom(new CallLogActionResult(result.Success, LoadDelivery(info)));
        return result.Success ? response.AddSuccessMessage(result.Message) : response.AddErrorMessage(result.Message);
    }

    private async Task<CallLogInfo?> LoadAsync(CancellationToken cancellationToken)
    {
        var info = await callLogProvider.GetAsync(CallLogId, cancellationToken);
        if (info is null || RequiredWebhook is not { } required)
        {
            return info;
        }

        return info.CallLogDirection == required.Direction.ToString() && info.CallLogWebhookID == required.WebhookId ? info : null;
    }

    private CallLogDelivery? LoadDelivery(CallLogInfo info)
    {
        if (info.CallLogDirection != nameof(WebhookCallDirection.Outgoing) || info.CallLogDeliveryID <= 0)
        {
            return null;
        }

        var state = deliveryStore.Load(info.CallLogDeliveryID);
        return state is null ? new CallLogDelivery(info.CallLogDeliveryID, "Deleted", 0, 0, false, false, false) : CallLogDetailMapper.ToDelivery(state);
    }
}

/// <summary>
/// Call from the application's call log.
/// </summary>
internal sealed class CallLogDetailPage(
    IInfoProvider<CallLogInfo> callLogProvider,
    WebhookCallLogNames names,
    WebhookDeliveryStore deliveryStore,
    IWebhookDeliveryService deliveryService,
    WebhookDeadLetterService deadLetters,
    IUIPermissionEvaluator permissionEvaluator)
    : CallLogDetailPageBase(callLogProvider, names, deliveryStore, deliveryService, deadLetters, permissionEvaluator)
{
    [PageParameter(typeof(IntPageModelBinder))]
    public int ObjectId { get; set; }

    protected override int CallLogId => ObjectId;
}

/// <summary>
/// Call from an outgoing webhook's Call log tab.
/// </summary>
internal sealed class OutgoingWebhookCallLogDetailPage(
    IInfoProvider<CallLogInfo> callLogProvider,
    WebhookCallLogNames names,
    WebhookDeliveryStore deliveryStore,
    IWebhookDeliveryService deliveryService,
    WebhookDeadLetterService deadLetters,
    IUIPermissionEvaluator permissionEvaluator)
    : CallLogDetailPageBase(callLogProvider, names, deliveryStore, deliveryService, deadLetters, permissionEvaluator)
{
    [PageParameter(typeof(IntPageModelBinder), typeof(OutgoingWebhookEditSection))]
    public int WebhookId { get; set; }

    [PageParameter(typeof(IntPageModelBinder))]
    public int ObjectId { get; set; }

    protected override int CallLogId => ObjectId;

    protected override (WebhookCallDirection Direction, int WebhookId)? RequiredWebhook => (WebhookCallDirection.Outgoing, WebhookId);
}

/// <summary>
/// Call from an incoming webhook's Call log tab.
/// </summary>
internal sealed class IncomingWebhookCallLogDetailPage(
    IInfoProvider<CallLogInfo> callLogProvider,
    WebhookCallLogNames names,
    WebhookDeliveryStore deliveryStore,
    IWebhookDeliveryService deliveryService,
    WebhookDeadLetterService deadLetters,
    IUIPermissionEvaluator permissionEvaluator)
    : CallLogDetailPageBase(callLogProvider, names, deliveryStore, deliveryService, deadLetters, permissionEvaluator)
{
    [PageParameter(typeof(IntPageModelBinder), typeof(IncomingWebhookEditSection))]
    public int WebhookId { get; set; }

    [PageParameter(typeof(IntPageModelBinder))]
    public int ObjectId { get; set; }

    protected override int CallLogId => ObjectId;

    protected override (WebhookCallDirection Direction, int WebhookId)? RequiredWebhook => (WebhookCallDirection.Incoming, WebhookId);
}

/// <summary>
/// Client properties of the call detail template.
/// </summary>
internal sealed class CallLogDetailClientProperties : TemplateClientProperties
{
    /// <summary>The call; <see langword="null"/> when it does not exist (purged).</summary>
    public CallLogCall? Call { get; set; }

    /// <summary>The outgoing delivery of the call.</summary>
    public CallLogDelivery? Delivery { get; set; }

    /// <summary>Whether the call is a dead-lettered queued incoming call that can be queued again.</summary>
    public bool IncomingReplayAvailable { get; set; }

    /// <summary>Whether the user has <see cref="WebhooksPermissions.REPLAY"/>.</summary>
    public bool CanReplay { get; set; }

}

/// <summary>A header name and its (redacted) value.</summary>
internal sealed record CallLogHeader(string Name, string Value);

/// <summary>One call as the detail page shows it.</summary>
internal sealed record CallLogCall(
    int Id,
    string Direction,
    string WebhookName,
    string? WebhookPath,
    string Status,
    int? HttpStatusCode,
    int? DurationMs,
    int? Attempt,
    string? MessageId,
    int? DeliveryId,
    string? Method,
    string? Url,
    string CreatedWhen,
    string? Error,
    bool DetailsKept,
    IReadOnlyList<CallLogHeader> RequestHeaders,
    string? RequestBody,
    IReadOnlyList<CallLogHeader> ResponseHeaders,
    string? ResponseBody);

/// <summary>State of an outgoing delivery and the actions it allows.</summary>
internal sealed record CallLogDelivery(int Id, string Status, int AttemptCount, long SequenceNumber, bool BlocksWebhook, bool CanReplay, bool CanSkip);

/// <summary>Result of the replay and skip commands.</summary>
internal sealed record CallLogActionResult(bool Success, CallLogDelivery? Delivery);

/// <summary>
/// Maps call log rows for the detail page (pure parts unit tested).
/// </summary>
internal static class CallLogDetailMapper
{
    public static async Task<CallLogCall> ToCallAsync(CallLogInfo info, WebhookCallLogNames names)
    {
        var lookup = await names.Load();
        var direction = info.CallLogDirection == nameof(WebhookCallDirection.Incoming) ? WebhookCallDirection.Incoming : WebhookCallDirection.Outgoing;
        bool exists = (direction == WebhookCallDirection.Incoming ? lookup.Incoming : lookup.Outgoing).ContainsKey(info.CallLogWebhookID);
        var requestHeaders = ParseHeaders(info.CallLogRequestHeaders);
        var responseHeaders = ParseHeaders(info.CallLogResponseHeaders);

        return new CallLogCall(
            info.CallLogID,
            direction.ToString(),
            lookup.Name(direction.ToString(), info.CallLogWebhookID),
            exists ? WebhookAdminPaths.Webhook(direction, info.CallLogWebhookID) : null,
            info.CallLogStatus,
            info.CallLogHttpStatusCode > 0 ? info.CallLogHttpStatusCode : null,
            info.GetValue(nameof(CallLogInfo.CallLogDurationMs)) is null ? null : info.CallLogDurationMs,
            info.CallLogAttemptNumber > 0 ? info.CallLogAttemptNumber : null,
            NullIfEmpty(info.CallLogMessageID),
            info.CallLogDeliveryID > 0 ? info.CallLogDeliveryID : null,
            NullIfEmpty(info.CallLogRequestMethod),
            NullIfEmpty(info.CallLogRequestUrl),
            info.CallLogCreatedWhen.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            NullIfEmpty(info.CallLogError),
            requestHeaders.Count > 0 || responseHeaders.Count > 0 || !string.IsNullOrEmpty(info.CallLogRequestBody) || !string.IsNullOrEmpty(info.CallLogResponseBody),
            requestHeaders,
            PrettyJson(info.CallLogRequestBody),
            responseHeaders,
            PrettyJson(info.CallLogResponseBody));
    }

    public static CallLogDelivery ToDelivery(DeliveryState state)
    {
        bool blocks = state.WebhookStatus == OutgoingWebhookState.Blocked && state.WebhookBlockedDeliveryId == state.DeliveryId;
        bool finished = state.Status is WebhookDeliveryStatus.Failed or WebhookDeliveryStatus.Skipped or WebhookDeliveryStatus.Dropped or WebhookDeliveryStatus.Succeeded;

        return new CallLogDelivery(
            state.DeliveryId,
            state.Status.ToString(),
            state.AttemptCount,
            state.SequenceNumber,
            blocks,
            CanReplay: finished && state.WebhookExists,
            CanSkip: state.Status is WebhookDeliveryStatus.Failed or WebhookDeliveryStatus.Pending);
    }

    /// <summary>
    /// A queued incoming call that gave up and went to the dead-letter queue.
    /// </summary>
    public static bool IsDeadLetteredIncoming(string? direction, string? status, string? error) =>
        direction == nameof(WebhookCallDirection.Incoming)
        && status == nameof(WebhookCallStatus.Failed)
        && (error ?? string.Empty).Contains("dead-letter", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Headers stored as a JSON object (redacted by the call log writer).
    /// </summary>
    public static IReadOnlyList<CallLogHeader> ParseHeaders(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            var headers = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
            return headers is null ? [] : [.. headers.OrderBy(h => h.Key, StringComparer.OrdinalIgnoreCase).Select(h => new CallLogHeader(h.Key, h.Value))];
        }
        catch (JsonException)
        {
            return [new CallLogHeader("(headers)", json)];
        }
    }

    /// <summary>
    /// Indented JSON when the body is JSON; otherwise the body as stored.
    /// </summary>
    public static string? PrettyJson(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            return JsonSerializer.Serialize(document.RootElement, indented);
        }
        catch (JsonException)
        {
            return body;
        }
    }

    private static readonly JsonSerializerOptions indented = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;
}
