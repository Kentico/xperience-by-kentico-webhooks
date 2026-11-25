namespace Kentico.Xperience.Labs.Webhooks.Admin.Outgoing;

/// <summary>
/// Builds the HTTP request for an outgoing webhook from the event envelope. Register an implementation with
/// <see cref="IKenticoLabsWebhooksBuilder.AddOutgoingTransformer{TTransformer}(string, string?)"/>; administrators
/// then pick it on the webhook. Resolved from a DI scope per send.
/// </summary>
/// <remarks>
/// The sender adds the Standard Webhooks headers (<c>webhook-id</c>, <c>webhook-timestamp</c>, <c>webhook-signature</c>)
/// and target authentication after the transform, replacing headers with those names.
/// Implement <see cref="IOutgoingWebhookTransformer{TSettings}"/> when the transformer has settings.
/// </remarks>
public interface IOutgoingWebhookTransformer
{
    /// <summary>
    /// Whether <see cref="TransformBatchAsync(OutgoingWebhookBatchContext, CancellationToken)"/> is implemented.
    /// </summary>
    public bool SupportsBatching => false;

    /// <summary>
    /// Builds the request for one envelope.
    /// </summary>
    public Task<OutgoingWebhookRequest> TransformAsync(OutgoingWebhookContext context, CancellationToken cancellationToken);

    /// <summary>
    /// Builds one request for several envelopes, in sequence order. Only called when <see cref="SupportsBatching"/> is true.
    /// </summary>
    public Task<OutgoingWebhookRequest> TransformBatchAsync(OutgoingWebhookBatchContext context, CancellationToken cancellationToken) =>
        throw new NotSupportedException($"{GetType().FullName} does not support batching.");
}

/// <summary>
/// An <see cref="IOutgoingWebhookTransformer"/> with a settings model. Settings properties with admin form component
/// attributes are shown on the webhook's Settings tab and stored as JSON on the webhook.
/// </summary>
/// <typeparam name="TSettings">Settings model.</typeparam>
public interface IOutgoingWebhookTransformer<TSettings> : IOutgoingWebhookTransformer
    where TSettings : class, new()
{
    /// <summary>
    /// Builds the request for one envelope with typed settings.
    /// </summary>
    public Task<OutgoingWebhookRequest> TransformAsync(OutgoingWebhookContext<TSettings> context, CancellationToken cancellationToken);

    /// <summary>
    /// Builds one request for several envelopes with typed settings.
    /// </summary>
    public Task<OutgoingWebhookRequest> TransformBatchAsync(OutgoingWebhookBatchContext<TSettings> context, CancellationToken cancellationToken) =>
        throw new NotSupportedException($"{GetType().FullName} does not support batching.");

    Task<OutgoingWebhookRequest> IOutgoingWebhookTransformer.TransformAsync(OutgoingWebhookContext context, CancellationToken cancellationToken) =>
        TransformAsync(context.WithSettings<TSettings>(), cancellationToken);

    Task<OutgoingWebhookRequest> IOutgoingWebhookTransformer.TransformBatchAsync(OutgoingWebhookBatchContext context, CancellationToken cancellationToken) =>
        TransformBatchAsync(context.WithSettings<TSettings>(), cancellationToken);
}
