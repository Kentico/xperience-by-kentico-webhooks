namespace Kentico.Xperience.Labs.Webhooks.Admin.Incoming;

/// <summary>
/// Handles the verified payload of an incoming webhook. Register an implementation with
/// <see cref="IKenticoLabsWebhooksBuilder.AddIncomingProcessor{TProcessor}(string, string?)"/>; administrators then
/// pick it on the webhook. Resolved from a DI scope per call.
/// </summary>
/// <remarks>Implement <see cref="IIncomingWebhookProcessor{TSettings}"/> when the processor has settings.</remarks>
public interface IIncomingWebhookProcessor
{
    /// <summary>
    /// Processes one incoming call. Runs after authentication, size and rate checks, and duplicate detection.
    /// </summary>
    /// <param name="context">The request and the webhook it was sent to.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// The result. In inline mode it becomes the HTTP response; in queued mode <see cref="IncomingWebhookResult.RetryLater"/>
    /// puts the call back on the queue.
    /// </returns>
    public Task<IncomingWebhookResult> ProcessAsync(IncomingWebhookContext context, CancellationToken cancellationToken);
}

/// <summary>
/// An <see cref="IIncomingWebhookProcessor"/> with a settings model. Settings properties with admin form component
/// attributes are shown on the webhook's Settings tab and stored as JSON on the webhook.
/// </summary>
/// <typeparam name="TSettings">Settings model.</typeparam>
public interface IIncomingWebhookProcessor<TSettings> : IIncomingWebhookProcessor
    where TSettings : class, new()
{
    /// <summary>
    /// Processes one incoming call with typed settings.
    /// </summary>
    public Task<IncomingWebhookResult> ProcessAsync(IncomingWebhookContext<TSettings> context, CancellationToken cancellationToken);

    Task<IncomingWebhookResult> IIncomingWebhookProcessor.ProcessAsync(IncomingWebhookContext context, CancellationToken cancellationToken) =>
        ProcessAsync(context.WithSettings<TSettings>(), cancellationToken);
}
