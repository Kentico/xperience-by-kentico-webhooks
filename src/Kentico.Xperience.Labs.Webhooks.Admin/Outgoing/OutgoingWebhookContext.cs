using Kentico.Xperience.Labs.Webhooks.Admin.Components;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Outgoing;

/// <summary>
/// Shared part of the contexts passed to an <see cref="IOutgoingWebhookTransformer"/>.
/// </summary>
public abstract class OutgoingWebhookContextBase
{
    /// <summary>
    /// Creates the context.
    /// </summary>
    protected OutgoingWebhookContextBase(WebhookReference webhook, Uri targetUrl, string? settingsJson, int attemptNumber)
    {
        ArgumentNullException.ThrowIfNull(webhook);
        ArgumentNullException.ThrowIfNull(targetUrl);

        Webhook = webhook;
        TargetUrl = targetUrl;
        SettingsJson = settingsJson;
        AttemptNumber = attemptNumber;
    }

    /// <summary>
    /// The outgoing webhook.
    /// </summary>
    public WebhookReference Webhook { get; }

    /// <summary>
    /// Target URL configured on the webhook. Default URL of the request.
    /// </summary>
    public Uri TargetUrl { get; }

    /// <summary>
    /// Transformer settings JSON stored on the webhook.
    /// </summary>
    public string? SettingsJson { get; }

    /// <summary>
    /// 1 for the first send attempt.
    /// </summary>
    public int AttemptNumber { get; }

    /// <summary>
    /// Settings deserialized from <see cref="SettingsJson"/>; a new instance when none are stored.
    /// </summary>
    public TSettings GetSettings<TSettings>()
        where TSettings : class, new() => WebhookSettingsSerializer.Deserialize<TSettings>(SettingsJson);
}

/// <summary>
/// Context for transforming one envelope.
/// </summary>
public class OutgoingWebhookContext : OutgoingWebhookContextBase
{
    /// <summary>
    /// Creates the context.
    /// </summary>
    public OutgoingWebhookContext(WebhookReference webhook, Uri targetUrl, WebhookEnvelope envelope, string? settingsJson, int attemptNumber = 1)
        : base(webhook, targetUrl, settingsJson, attemptNumber)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        Envelope = envelope;
    }

    /// <summary>
    /// The event to send.
    /// </summary>
    public WebhookEnvelope Envelope { get; }

    /// <summary>
    /// Returns a typed copy of this context.
    /// </summary>
    public OutgoingWebhookContext<TSettings> WithSettings<TSettings>()
        where TSettings : class, new() =>
        this as OutgoingWebhookContext<TSettings>
            ?? new OutgoingWebhookContext<TSettings>(Webhook, TargetUrl, Envelope, SettingsJson, AttemptNumber, GetSettings<TSettings>());
}

/// <summary>
/// Context for transforming one envelope, with typed settings.
/// </summary>
public sealed class OutgoingWebhookContext<TSettings> : OutgoingWebhookContext
    where TSettings : class, new()
{
    /// <summary>
    /// Creates the context.
    /// </summary>
    public OutgoingWebhookContext(WebhookReference webhook, Uri targetUrl, WebhookEnvelope envelope, string? settingsJson, int attemptNumber, TSettings settings)
        : base(webhook, targetUrl, envelope, settingsJson, attemptNumber)
    {
        ArgumentNullException.ThrowIfNull(settings);

        Settings = settings;
    }

    /// <summary>
    /// Transformer settings stored on the webhook.
    /// </summary>
    public TSettings Settings { get; }
}

/// <summary>
/// Context for transforming several envelopes into one request.
/// </summary>
public class OutgoingWebhookBatchContext : OutgoingWebhookContextBase
{
    /// <summary>
    /// Creates the context.
    /// </summary>
    public OutgoingWebhookBatchContext(WebhookReference webhook, Uri targetUrl, IReadOnlyList<WebhookEnvelope> envelopes, string? settingsJson, int attemptNumber = 1)
        : base(webhook, targetUrl, settingsJson, attemptNumber)
    {
        ArgumentNullException.ThrowIfNull(envelopes);
        if (envelopes.Count == 0)
        {
            throw new ArgumentException("A batch needs at least one envelope.", nameof(envelopes));
        }

        Envelopes = envelopes;
    }

    /// <summary>
    /// The events to send, in sequence order.
    /// </summary>
    public IReadOnlyList<WebhookEnvelope> Envelopes { get; }

    /// <summary>
    /// Returns a typed copy of this context.
    /// </summary>
    public OutgoingWebhookBatchContext<TSettings> WithSettings<TSettings>()
        where TSettings : class, new() =>
        this as OutgoingWebhookBatchContext<TSettings>
            ?? new OutgoingWebhookBatchContext<TSettings>(Webhook, TargetUrl, Envelopes, SettingsJson, AttemptNumber, GetSettings<TSettings>());
}

/// <summary>
/// Context for transforming several envelopes into one request, with typed settings.
/// </summary>
public sealed class OutgoingWebhookBatchContext<TSettings> : OutgoingWebhookBatchContext
    where TSettings : class, new()
{
    /// <summary>
    /// Creates the context.
    /// </summary>
    public OutgoingWebhookBatchContext(WebhookReference webhook, Uri targetUrl, IReadOnlyList<WebhookEnvelope> envelopes, string? settingsJson, int attemptNumber, TSettings settings)
        : base(webhook, targetUrl, envelopes, settingsJson, attemptNumber)
    {
        ArgumentNullException.ThrowIfNull(settings);

        Settings = settings;
    }

    /// <summary>
    /// Transformer settings stored on the webhook.
    /// </summary>
    public TSettings Settings { get; }
}
