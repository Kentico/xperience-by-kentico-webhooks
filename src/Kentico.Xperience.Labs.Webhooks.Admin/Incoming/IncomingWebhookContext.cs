using System.Text;
using System.Text.Json;

using Kentico.Xperience.Labs.Webhooks.Admin.Components;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Incoming;

/// <summary>
/// An incoming call handed to an <see cref="IIncomingWebhookProcessor"/>.
/// </summary>
public class IncomingWebhookContext
{
    /// <summary>
    /// Creates the context.
    /// </summary>
    /// <param name="webhook">The webhook the call was sent to.</param>
    /// <param name="messageId">The <c>webhook-id</c> header, or the sender's delivery ID.</param>
    /// <param name="timestamp">The <c>webhook-timestamp</c> header, or the time the call was received.</param>
    /// <param name="headers">Request headers (not redacted). Keys are case insensitive.</param>
    /// <param name="body">Raw request body.</param>
    /// <param name="contentType">Request content type.</param>
    /// <param name="settingsJson">Processor settings stored on the webhook.</param>
    /// <param name="isQueued">Whether the call is processed from the queue.</param>
    /// <param name="attemptNumber">1 for the first processing attempt.</param>
    public IncomingWebhookContext(
        WebhookReference webhook,
        string messageId,
        DateTimeOffset timestamp,
        IReadOnlyDictionary<string, string> headers,
        ReadOnlyMemory<byte> body,
        string? contentType,
        string? settingsJson,
        bool isQueued = false,
        int attemptNumber = 1)
    {
        ArgumentNullException.ThrowIfNull(webhook);
        ArgumentNullException.ThrowIfNull(messageId);
        ArgumentNullException.ThrowIfNull(headers);

        Webhook = webhook;
        MessageId = messageId;
        Timestamp = timestamp;
        Headers = headers is Dictionary<string, string> { Comparer: var c } && c == StringComparer.OrdinalIgnoreCase
            ? headers
            : new Dictionary<string, string>(headers, StringComparer.OrdinalIgnoreCase);
        Body = body;
        ContentType = contentType;
        SettingsJson = settingsJson;
        IsQueued = isQueued;
        AttemptNumber = attemptNumber;
    }

    /// <summary>
    /// Copies another context.
    /// </summary>
    protected IncomingWebhookContext(IncomingWebhookContext other)
        : this(
            (other ?? throw new ArgumentNullException(nameof(other))).Webhook,
            other.MessageId,
            other.Timestamp,
            other.Headers,
            other.Body,
            other.ContentType,
            other.SettingsJson,
            other.IsQueued,
            other.AttemptNumber)
    {
    }

    /// <summary>
    /// The webhook the call was sent to.
    /// </summary>
    public WebhookReference Webhook { get; }

    /// <summary>
    /// The <c>webhook-id</c> header, or the sender's delivery ID. Used for duplicate detection.
    /// </summary>
    public string MessageId { get; }

    /// <summary>
    /// The <c>webhook-timestamp</c> header, or the time the call was received.
    /// </summary>
    public DateTimeOffset Timestamp { get; }

    /// <summary>
    /// Request headers, not redacted. Keys are case insensitive; repeated headers are joined with a comma.
    /// </summary>
    public IReadOnlyDictionary<string, string> Headers { get; }

    /// <summary>
    /// Raw request body.
    /// </summary>
    public ReadOnlyMemory<byte> Body { get; }

    /// <summary>
    /// Request content type, if sent.
    /// </summary>
    public string? ContentType { get; }

    /// <summary>
    /// Processor settings JSON stored on the webhook.
    /// </summary>
    public string? SettingsJson { get; }

    /// <summary>
    /// Whether the call is processed from the queue (the sender already got <c>202 Accepted</c>).
    /// </summary>
    public bool IsQueued { get; }

    /// <summary>
    /// 1 for the first processing attempt; higher after <see cref="IncomingWebhookResult.RetryLater"/>.
    /// </summary>
    public int AttemptNumber { get; }

    /// <summary>
    /// Body decoded as UTF-8.
    /// </summary>
    public string BodyAsString() => Encoding.UTF8.GetString(Body.Span);

    /// <summary>
    /// Body parsed as JSON. Throws <see cref="JsonException"/> when the body is not JSON.
    /// </summary>
    public JsonElement BodyAsJson()
    {
        using var document = JsonDocument.Parse(Body);
        return document.RootElement.Clone();
    }

    /// <summary>
    /// Body deserialized to <typeparamref name="T"/> (web JSON defaults unless <paramref name="options"/> is given).
    /// </summary>
    public T? DeserializeBody<T>(JsonSerializerOptions? options = null) =>
        JsonSerializer.Deserialize<T>(Body.Span, options ?? WebhookSettingsSerializer.Options);

    /// <summary>
    /// Settings deserialized from <see cref="SettingsJson"/>; a new instance when none are stored.
    /// </summary>
    public TSettings GetSettings<TSettings>()
        where TSettings : class, new() => WebhookSettingsSerializer.Deserialize<TSettings>(SettingsJson);

    /// <summary>
    /// Returns a typed copy of this context.
    /// </summary>
    public IncomingWebhookContext<TSettings> WithSettings<TSettings>()
        where TSettings : class, new() =>
        this as IncomingWebhookContext<TSettings> ?? new IncomingWebhookContext<TSettings>(this, GetSettings<TSettings>());
}

/// <summary>
/// An <see cref="IncomingWebhookContext"/> with typed processor settings.
/// </summary>
/// <typeparam name="TSettings">Settings model.</typeparam>
public sealed class IncomingWebhookContext<TSettings> : IncomingWebhookContext
    where TSettings : class, new()
{
    /// <summary>
    /// Creates a typed copy of <paramref name="context"/>.
    /// </summary>
    public IncomingWebhookContext(IncomingWebhookContext context, TSettings settings)
        : base(context)
    {
        ArgumentNullException.ThrowIfNull(settings);

        Settings = settings;
    }

    /// <summary>
    /// Processor settings stored on the webhook.
    /// </summary>
    public TSettings Settings { get; }
}
