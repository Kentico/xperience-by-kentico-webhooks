using System.Globalization;
using System.Text;
using System.Text.Json;

using CMS.DataEngine;

using Kentico.Xperience.Labs.Webhooks.Admin.Data;
using Kentico.Xperience.Labs.Webhooks.Admin.Logging;
using Kentico.Xperience.Labs.Webhooks.Admin.Outgoing;
using Kentico.Xperience.Labs.Webhooks.Admin.Outgoing.Delivery;
using Kentico.Xperience.Labs.Webhooks.Admin.Security;

using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Operations;

/// <summary>
/// Sample events of the test console.
/// </summary>
internal static class WebhookSampleEvents
{
    /// <summary>
    /// Event type of a test console ping. Webhooks cannot subscribe to it; it is only sent from the test console.
    /// </summary>
    public const string PING = "webhook.ping";

    /// <summary>
    /// Event types the console can send, with display names: the ping first, then the built-in types.
    /// </summary>
    public static IReadOnlyList<(string Type, string DisplayName)> Types { get; } =
        [(PING, "Ping (webhook.ping)"), .. WebhookEventTypes.BuiltIn.Select(t => (t.Type, $"{t.DisplayName} ({t.Type})"))];

    public static bool IsKnown(string? type) => Types.Any(t => t.Type == type);

    /// <summary>
    /// Sample <c>data</c> of an event type, shaped like the real events (see the usage guide).
    /// </summary>
    public static object Data(string type, DateTimeOffset now) => type switch
    {
        PING => new { message = "Test from the Webhooks (Labs) test console.", sentAt = now },
        WebhookEventTypes.OBJECT_CREATED or WebhookEventTypes.OBJECT_UPDATED or WebhookEventTypes.OBJECT_DELETED => new
        {
            objectType = "om.contact",
            id = 1,
            guid = Guid.Empty,
            codeName = (string?)null,
            displayName = "Sample Contact",
            changedColumns = type == WebhookEventTypes.OBJECT_UPDATED ? new[] { "ContactEmail" } : null,
            fields = new { ContactFirstName = "Sample", ContactLastName = "Contact", ContactEmail = "sample@example.com" },
        },
        WebhookEventTypes.CONTENT_PUBLISHED or WebhookEventTypes.CONTENT_UNPUBLISHED or WebhookEventTypes.CONTENT_DELETED => new
        {
            id = 1,
            guid = Guid.Empty,
            name = "SampleItem",
            displayName = "Sample content item",
            contentType = "Sample.Article",
            language = "en",
            workspace = "KenticoDefault",
        },
        WebhookEventTypes.PAGE_PUBLISHED or WebhookEventTypes.PAGE_UNPUBLISHED or WebhookEventTypes.PAGE_DELETED => new
        {
            id = 1,
            guid = Guid.Empty,
            name = "SamplePage",
            displayName = "Sample page",
            contentType = "Sample.ArticlePage",
            language = "en",
            channel = "SampleWebsite",
            treePath = "/sample-page",
        },
        WebhookEventTypes.FORM_SUBMITTED => new
        {
            form = "SampleForm",
            formDisplayName = "Sample form",
            itemId = 1,
            channel = "SampleWebsite",
            fields = new { Email = "sample@example.com", Message = "Hello" },
        },
        WebhookEventTypes.WORKFLOW_STEP_CHANGED => new
        {
            itemKind = "content",
            id = 1,
            guid = Guid.Empty,
            name = "SampleItem",
            contentType = "Sample.Article",
            language = "en",
            originalStep = "Draft",
            step = "Review",
            userId = 1,
        },
        _ => new { message = "Sample event." },
    };
}

/// <summary>
/// Result of a test console send.
/// </summary>
public sealed record WebhookTestSendResult(
    bool Success,
    string MessageId,
    string EventType,
    int? StatusCode,
    int DurationMs,
    string? Error,
    string? RequestUrl,
    string? RequestHeaders,
    string? RequestBody,
    string? ResponseBody,
    int CallLogId,
    string? CallLogPath);

/// <summary>
/// Request and response details the test console shows: from the saved call log row, or, when no row was written,
/// redacted the same way the call log writer does.
/// </summary>
internal sealed record WebhookTestConsoleCall(string? RequestUrl, string? RequestHeaders, string? RequestBody, string? ResponseBody)
{
    public static WebhookTestConsoleCall FromSaved(CallLogInfo info) =>
        new(
            NullIfEmpty(info.CallLogRequestUrl),
            NullIfEmpty(info.CallLogRequestHeaders),
            NullIfEmpty(info.CallLogRequestBody),
            NullIfEmpty(info.CallLogResponseBody));

    public static WebhookTestConsoleCall FromEntry(WebhookCallLogEntry entry, WebhookCallLogRedactor redactor) =>
        new(
            entry.RequestUrl is null ? null : WebhookCallLogWriter.StoredUrl(entry.RequestUrl),
            WebhookCallLogRedactor.RedactHeaders(entry.RequestHeaders),
            redactor.RedactBody(entry.RequestBody, entry.RequestContentType),
            redactor.RedactBody(entry.ResponseBody, entry.ResponseContentType));

    private static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;
}

/// <summary>
/// What an incoming webhook expects, for the test console: endpoint, signed content, signature, and a curl command.
/// </summary>
public sealed record WebhookSignaturePreview(
    string EndpointUrl,
    string AuthType,
    string MessageId,
    long Timestamp,
    string SignedContent,
    string? Signature,
    string Curl,
    string? Note);

/// <summary>
/// Pure builder of <see cref="WebhookSignaturePreview"/> (unit tested).
/// </summary>
internal static class WebhookSignaturePreviewBuilder
{
    public const string SIGNATURE_PLACEHOLDER = "<signature>";
    public const string API_KEY_PLACEHOLDER = "<api-key>";

    /// <summary>
    /// Builds the preview. With <paramref name="secret"/> the signature is computed; without it the curl command has
    /// a placeholder. The secret itself never appears in the result.
    /// </summary>
    public static WebhookSignaturePreview Build(string endpointUrl, WebhookAuthType authType, string apiKeyHeader, string messageId, long timestamp, string body, string? secret)
    {
        string signedContent = $"{messageId}.{timestamp.ToString(CultureInfo.InvariantCulture)}.{body}";
        var curl = new StringBuilder();
        curl.Append(CultureInfo.InvariantCulture, $"curl -X POST {Quote(endpointUrl)} \\\n");
        curl.Append("  -H 'Content-Type: application/json' \\\n");

        string? signature = null;
        string? note = null;
        if (authType == WebhookAuthType.ApiKey)
        {
            curl.Append(CultureInfo.InvariantCulture, $"  -H {Quote($"{apiKeyHeader}: {API_KEY_PLACEHOLDER}")} \\\n");
            curl.Append(CultureInfo.InvariantCulture, $"  -H {Quote($"X-Request-Id: {messageId}")} \\\n");
            note = $"Replace {API_KEY_PLACEHOLDER} with the API key. It is shown only once, when it is generated.";
        }
        else
        {
            if (!string.IsNullOrEmpty(secret))
            {
                signature = StandardWebhooks.Sign(messageId, DateTimeOffset.FromUnixTimeSeconds(timestamp), Encoding.UTF8.GetBytes(body), secret);
            }
            else
            {
                note = $"Enter the signing secret to compute the signature, or replace {SIGNATURE_PLACEHOLDER}: v1, then the Base64 HMAC-SHA256 of the signed content with the secret's key.";
            }

            curl.Append(CultureInfo.InvariantCulture, $"  -H {Quote($"{StandardWebhooks.HEADER_ID}: {messageId}")} \\\n");
            curl.Append(CultureInfo.InvariantCulture, $"  -H {Quote($"{StandardWebhooks.HEADER_TIMESTAMP}: {timestamp.ToString(CultureInfo.InvariantCulture)}")} \\\n");
            curl.Append(CultureInfo.InvariantCulture, $"  -H {Quote($"{StandardWebhooks.HEADER_SIGNATURE}: {signature ?? SIGNATURE_PLACEHOLDER}")} \\\n");
        }

        curl.Append(CultureInfo.InvariantCulture, $"  --data-raw {Quote(body)}");

        return new WebhookSignaturePreview(endpointUrl, authType.ToString(), messageId, timestamp, signedContent, signature, curl.ToString(), note);
    }

    /// <summary>
    /// POSIX shell single quotes ('it'\''s').
    /// </summary>
    internal static string Quote(string value) => "'" + value.Replace("'", "'\\''", StringComparison.Ordinal) + "'";
}

/// <summary>
/// Test console: sends a ping or a sample event straight to an outgoing webhook's target (same transformer, signing,
/// URL rules, and credentials as deliveries, but no delivery row: the order, sequence numbers, and Blocked state are not
/// affected), and previews what an incoming webhook expects. Every test payload has <c>"test": true</c>.
/// </summary>
internal sealed class WebhookTestConsoleService(
    IInfoProvider<OutgoingWebhookInfo> outgoingProvider,
    IInfoProvider<IncomingWebhookInfo> incomingProvider,
    IInfoProvider<CallLogInfo> callLogProvider,
    IWebhookRequestSender sender,
    IWebhookCallLogWriter callLog,
    IWebhookSecretProtector protector,
    IWebhooksEventLogger logger,
    IOptionsMonitor<KenticoLabsWebhooksOptions> options,
    TimeProvider timeProvider)
{
    private const int MAX_SHOWN_BODY = 4000;

    public async Task<WebhookTestSendResult?> SendAsync(int webhookId, string eventType, CancellationToken cancellationToken)
    {
        var webhook = await outgoingProvider.GetAsync(webhookId, cancellationToken);
        if (webhook is null)
        {
            return null;
        }

        string type = WebhookSampleEvents.IsKnown(eventType) ? eventType : WebhookSampleEvents.PING;
        var now = timeProvider.GetUtcNow();
        var envelope = new WebhookEnvelope
        {
            Id = WebhookEnvelope.NewMessageId(),
            Type = type,
            Timestamp = now,
            Data = JsonSerializer.SerializeToElement(WebhookSampleEvents.Data(type, now), WebhookSettingsSerializerOptions.Web),
            IsTest = true,
        };

        var result = await sender.SendAsync(webhook, [envelope], 1, cancellationToken);
        var entry = new WebhookCallLogEntry
        {
            Direction = WebhookCallDirection.Outgoing,
            WebhookId = webhook.OutgoingWebhookID,
            WebhookGuid = webhook.OutgoingWebhookGUID,
            Status = result.Success ? WebhookCallStatus.Succeeded : WebhookCallStatus.Failed,
            MessageId = result.MessageId,
            AttemptNumber = 1,
            HttpStatusCode = result.StatusCode,
            DurationMs = (int)result.Duration.TotalMilliseconds,
            RequestMethod = result.Method,
            RequestUrl = result.Url,
            Error = Join(result.Error, "Sent from the test console."),
            // The console shows the details, so the call log keeps them too.
            IncludeDetails = true,
            RequestHeaders = result.RequestHeaders,
            RequestBody = result.RequestBody,
            RequestContentType = result.RequestContentType,
            ResponseHeaders = result.ResponseHeaders,
            ResponseBody = result.ResponseBody,
            ResponseContentType = result.ResponseContentType,
        };
        int callLogId = callLog.Write(entry);

        // One path: the console shows the saved row, so Insert.Before handlers apply. Without a row, the same redaction.
        var saved = await LoadCallAsync(callLogId, cancellationToken);
        var shown = saved is null
            ? WebhookTestConsoleCall.FromEntry(entry, WebhookCallLogRedactor.FromOptions(options.CurrentValue))
            : WebhookTestConsoleCall.FromSaved(saved);

        return new WebhookTestSendResult(
            result.Success,
            result.MessageId,
            type,
            result.StatusCode,
            (int)result.Duration.TotalMilliseconds,
            result.Error,
            shown.RequestUrl,
            shown.RequestHeaders,
            Limit(shown.RequestBody),
            Limit(shown.ResponseBody),
            saved is null ? 0 : callLogId,
            saved is null ? null : WebhookAdminPaths.CallLogEntry(callLogId));
    }

    private async Task<CallLogInfo?> LoadCallAsync(int callLogId, CancellationToken cancellationToken)
    {
        if (callLogId <= 0)
        {
            return null;
        }

        try
        {
            return await callLogProvider.GetAsync(callLogId, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogException("TEST_CONSOLE_CALL_LOG_READ_FAILED", ex, $"Could not read call log row {callLogId} written by the test console.");

            return null;
        }
    }

    /// <summary>
    /// Signature preview of an incoming webhook. <paramref name="useStoredSecret"/> signs with the webhook's own secret
    /// (the caller checks the Update permission); otherwise <paramref name="secret"/> is used when given.
    /// </summary>
    public WebhookSignaturePreview? Preview(int webhookId, string endpointUrl, string? body, long? timestamp, string? secret, bool useStoredSecret)
    {
        var webhook = incomingProvider.Get(webhookId);
        if (webhook is null)
        {
            return null;
        }

        var authType = Enum.TryParse<WebhookAuthType>(webhook.IncomingWebhookAuthType, out var parsed) ? parsed : WebhookAuthType.StandardWebhooks;
        string? signingSecret = secret;
        string? note = null;
        if (useStoredSecret && authType == WebhookAuthType.StandardWebhooks)
        {
            if (protector.TryUnprotect(webhook.IncomingWebhookSigningSecret, WebhookSecretContext.For(webhook, nameof(IncomingWebhookInfo.IncomingWebhookSigningSecret)), out string? stored))
            {
                signingSecret = stored;
            }
            else
            {
                signingSecret = null;
                note = "The stored signing secret can't be used: it is not set or can't be decrypted in this environment. Generate a new one on the Authentication tab.";
            }
        }

        var preview = WebhookSignaturePreviewBuilder.Build(
            endpointUrl,
            authType,
            string.IsNullOrWhiteSpace(webhook.IncomingWebhookApiKeyHeaderName) ? "X-Api-Key" : webhook.IncomingWebhookApiKeyHeaderName,
            WebhookEnvelope.NewMessageId(),
            timestamp ?? timeProvider.GetUtcNow().ToUnixTimeSeconds(),
            string.IsNullOrEmpty(body) ? """{"message":"Hello from the test console"}""" : body,
            signingSecret);

        return note is null ? preview : preview with { Note = note };
    }

    private static string? Limit(string? value) =>
        value is null || value.Length <= MAX_SHOWN_BODY ? value : value[..MAX_SHOWN_BODY] + "…";

    private static string Join(string? first, string second)
    {
        if (string.IsNullOrWhiteSpace(first))
        {
            return second;
        }

        string trimmed = first.TrimEnd();
        return trimmed.EndsWith('.') ? $"{trimmed} {second}" : $"{trimmed}. {second}";
    }
}

/// <summary>
/// JSON options for sample data (web defaults: camelCase).
/// </summary>
internal static class WebhookSettingsSerializerOptions
{
    public static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
}
