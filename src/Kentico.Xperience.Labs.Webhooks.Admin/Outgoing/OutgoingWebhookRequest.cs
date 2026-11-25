using System.Text;
using System.Text.Json;

using Kentico.Xperience.Labs.Webhooks.Admin.Components;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Outgoing;

/// <summary>
/// The HTTP request an <see cref="IOutgoingWebhookTransformer"/> builds.
/// </summary>
public sealed class OutgoingWebhookRequest
{
    /// <summary>
    /// Creates a request.
    /// </summary>
    /// <param name="url">Absolute target URL. It passes the same URL rules as the webhook's target URL before sending.</param>
    /// <param name="body">Request body.</param>
    /// <param name="contentType">Body content type. Default <c>application/json</c>.</param>
    public OutgoingWebhookRequest(Uri url, ReadOnlyMemory<byte> body, string contentType = "application/json")
    {
        ArgumentNullException.ThrowIfNull(url);
        if (!url.IsAbsoluteUri)
        {
            throw new ArgumentException("The URL must be absolute.", nameof(url));
        }
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);

        Url = url;
        Body = body;
        ContentType = contentType;
    }

    /// <summary>
    /// Target URL.
    /// </summary>
    public Uri Url { get; }

    /// <summary>
    /// HTTP method. Default POST.
    /// </summary>
    public HttpMethod Method { get; init; } = HttpMethod.Post;

    /// <summary>
    /// Extra request headers. Standard Webhooks and target authentication headers are set by the sender.
    /// </summary>
    public IDictionary<string, string> Headers { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Request body.
    /// </summary>
    public ReadOnlyMemory<byte> Body { get; }

    /// <summary>
    /// Body content type.
    /// </summary>
    public string ContentType { get; }

    /// <summary>
    /// A JSON request to the webhook's target URL.
    /// </summary>
    /// <param name="context">Transformer context; its target URL is used.</param>
    /// <param name="body">Object serialized with web JSON defaults.</param>
    /// <param name="options">Serializer options, if not the defaults.</param>
    public static OutgoingWebhookRequest Json(OutgoingWebhookContextBase context, object body, JsonSerializerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(body);

        return new(context.TargetUrl, JsonSerializer.SerializeToUtf8Bytes(body, body.GetType(), options ?? WebhookSettingsSerializer.Options));
    }

    /// <summary>
    /// A text request to the webhook's target URL.
    /// </summary>
    public static OutgoingWebhookRequest Text(OutgoingWebhookContextBase context, string body, string contentType = "text/plain; charset=utf-8")
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(body);

        return new(context.TargetUrl, Encoding.UTF8.GetBytes(body), contentType);
    }
}
