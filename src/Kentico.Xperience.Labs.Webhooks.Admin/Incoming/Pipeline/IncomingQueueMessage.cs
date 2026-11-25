using System.Text.Json;
using System.Text.Json.Serialization;

using Azure.Storage.Blobs;

using Kentico.Xperience.Labs.Webhooks.Admin.Transport;

using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Incoming.Pipeline;

/// <summary>
/// Body of an inbox message: a queued incoming call. The request body is in <see cref="Body"/> (base64) or, when large
/// and the Azure transport is used, in the blob <see cref="BlobName"/>.
/// </summary>
internal sealed record IncomingQueueMessage
{
    public const int CURRENT_VERSION = 1;

    private static readonly JsonSerializerOptions jsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public int Version { get; init; } = CURRENT_VERSION;

    public required int WebhookId { get; init; }

    public required Guid WebhookGuid { get; init; }

    public required string MessageId { get; init; }

    public required DateTimeOffset Timestamp { get; init; }

    public required DateTimeOffset ReceivedWhen { get; init; }

    public string? ContentType { get; init; }

    public Dictionary<string, string> Headers { get; init; } = [];

    /// <summary>
    /// Request body, base64. <see langword="null"/> when it is in <see cref="BlobName"/>.
    /// </summary>
    public string? Body { get; init; }

    /// <summary>
    /// Blob holding the body in the incoming blob container.
    /// </summary>
    public string? BlobName { get; init; }

    public int BodyLength { get; init; }

    public string ToJson() => JsonSerializer.Serialize(this, jsonOptions);

    public static IncomingQueueMessage? TryParse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            var message = JsonSerializer.Deserialize<IncomingQueueMessage>(json, jsonOptions);
            return message is { Version: CURRENT_VERSION, WebhookGuid: var guid, MessageId: { Length: > 0 } } && guid != Guid.Empty
                && (message.Body is not null || message.BlobName is not null)
                ? message
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>
/// Builds inbox messages and reads their bodies back. Large bodies go to the blob container (Azure transport only);
/// the database transport keeps every body in the queue row; a custom inbox gets the body inline.
/// </summary>
internal interface IIncomingPayloadStore
{
    public Task<string> CreateMessageAsync(IncomingWebhookDefinition webhook, IncomingWebhookContext context, DateTimeOffset receivedWhen, CancellationToken cancellationToken);

    /// <summary>
    /// The body; <see langword="null"/> when its blob is missing.
    /// </summary>
    public Task<byte[]?> ReadBodyAsync(IncomingQueueMessage message, CancellationToken cancellationToken);

    public Task DeleteBodyAsync(IncomingQueueMessage message, CancellationToken cancellationToken);
}

internal sealed class IncomingPayloadStore(
    WebhookTransportProvider transport,
    IOptionsMonitor<KenticoLabsWebhooksOptions> options) : IIncomingPayloadStore
{
    // Azure Storage queue messages hold at most 64 KB; leave room for the XML envelope.
    internal const int MAX_AZURE_MESSAGE_CHARS = 60 * 1024;

    private readonly Lazy<BlobContainerClient?> container = new(transport.GetIncomingBlobContainer);

    /// <summary>
    /// Headers not kept in the queue message (credentials the processor does not need).
    /// </summary>
    internal static readonly string[] DroppedHeaders = ["Authorization", "Proxy-Authorization", "Cookie"];

    public async Task<string> CreateMessageAsync(IncomingWebhookDefinition webhook, IncomingWebhookContext context, DateTimeOffset receivedWhen, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(webhook);
        ArgumentNullException.ThrowIfNull(context);

        var message = new IncomingQueueMessage
        {
            WebhookId = webhook.Id,
            WebhookGuid = webhook.Guid,
            MessageId = context.MessageId,
            Timestamp = context.Timestamp,
            ReceivedWhen = receivedWhen,
            ContentType = context.ContentType,
            Headers = QueuedHeaders(context.Headers, webhook),
            Body = Convert.ToBase64String(context.Body.Span),
            BodyLength = context.Body.Length,
        };
        string inline = message.ToJson();

        var blobs = container.Value;
        if (!UseBlob(blobs is not null, context.Body.Length, inline.Length, options.CurrentValue.Incoming.LargeBodyThresholdBytes))
        {
            return inline;
        }

        string blobName = $"{webhook.Guid:D}/{receivedWhen.UtcDateTime:yyyyMMdd}/{Guid.NewGuid():N}";
        await blobs!.GetBlobClient(blobName).UploadAsync(BinaryData.FromBytes(context.Body), overwrite: true, cancellationToken);

        return (message with { Body = null, BlobName = blobName }).ToJson();
    }

    public async Task<byte[]?> ReadBodyAsync(IncomingQueueMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (message.Body is not null)
        {
            return Convert.FromBase64String(message.Body);
        }

        var blobs = container.Value;
        if (blobs is null || message.BlobName is null)
        {
            return null;
        }

        try
        {
            var content = await blobs.GetBlobClient(message.BlobName).DownloadContentAsync(cancellationToken);
            return content.Value.Content.ToArray();
        }
        catch (Azure.RequestFailedException ex) when (ex.Status == 404)
        {
            return null;
        }
    }

    public async Task DeleteBodyAsync(IncomingQueueMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (message.BlobName is not null && container.Value is { } blobs)
        {
            await blobs.GetBlobClient(message.BlobName).DeleteIfExistsAsync(cancellationToken: cancellationToken);
        }
    }

    /// <summary>
    /// Whether the body goes to a blob: only when a blob container exists, and the body is larger than the threshold
    /// or the inline message would not fit an Azure queue message.
    /// </summary>
    internal static bool UseBlob(bool blobAvailable, int bodyLength, int inlineMessageLength, int threshold) =>
        blobAvailable && (bodyLength > threshold || inlineMessageLength > MAX_AZURE_MESSAGE_CHARS);

    internal static Dictionary<string, string> QueuedHeaders(IReadOnlyDictionary<string, string> headers, IncomingWebhookDefinition webhook)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in headers)
        {
            bool dropped = DroppedHeaders.Contains(name, StringComparer.OrdinalIgnoreCase)
                || (webhook.AuthType == Data.WebhookAuthType.ApiKey && string.Equals(name, webhook.ApiKeyHeaderName, StringComparison.OrdinalIgnoreCase));
            if (!dropped)
            {
                result[name] = value;
            }
        }

        return result;
    }
}
