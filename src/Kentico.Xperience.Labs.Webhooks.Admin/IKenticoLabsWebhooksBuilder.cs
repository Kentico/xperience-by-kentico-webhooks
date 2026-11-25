using Kentico.Xperience.Labs.Webhooks.Admin.Components;
using Kentico.Xperience.Labs.Webhooks.Admin.Incoming;
using Kentico.Xperience.Labs.Webhooks.Admin.Outgoing;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Kentico.Xperience.Labs.Webhooks.Admin;

/// <summary>
/// Registers processors and transformers. Returned by <c>AddKenticoLabsWebhooks</c>.
/// </summary>
public interface IKenticoLabsWebhooksBuilder
{
    /// <summary>
    /// The application's service collection.
    /// </summary>
    public IServiceCollection Services { get; }

    /// <summary>
    /// Registers an incoming webhook processor (transient) under <paramref name="codeName"/>.
    /// </summary>
    /// <param name="codeName">Code name stored on webhooks, for example <c>acme.crm-lead</c>. Must be unique among processors.</param>
    /// <param name="displayName">Name shown in the administration. Default: the code name.</param>
    /// <exception cref="ArgumentException">The code name is not valid or is already registered.</exception>
    public IKenticoLabsWebhooksBuilder AddIncomingProcessor<TProcessor>(string codeName, string? displayName = null)
        where TProcessor : class, IIncomingWebhookProcessor;

    /// <summary>
    /// Registers an outgoing webhook transformer (transient) under <paramref name="codeName"/>.
    /// </summary>
    /// <param name="codeName">Code name stored on webhooks, for example <c>acme.slack</c>. Must be unique among transformers.</param>
    /// <param name="displayName">Name shown in the administration. Default: the code name.</param>
    /// <exception cref="ArgumentException">The code name is not valid or is already registered.</exception>
    public IKenticoLabsWebhooksBuilder AddOutgoingTransformer<TTransformer>(string codeName, string? displayName = null)
        where TTransformer : class, IOutgoingWebhookTransformer;
}

internal sealed class KenticoLabsWebhooksBuilder(IServiceCollection services) : IKenticoLabsWebhooksBuilder
{
    public IServiceCollection Services { get; } = services;

    public IKenticoLabsWebhooksBuilder AddIncomingProcessor<TProcessor>(string codeName, string? displayName = null)
        where TProcessor : class, IIncomingWebhookProcessor =>
        Add(WebhookComponentKind.IncomingProcessor, typeof(TProcessor), codeName, displayName);

    public IKenticoLabsWebhooksBuilder AddOutgoingTransformer<TTransformer>(string codeName, string? displayName = null)
        where TTransformer : class, IOutgoingWebhookTransformer =>
        Add(WebhookComponentKind.OutgoingTransformer, typeof(TTransformer), codeName, displayName);

    private KenticoLabsWebhooksBuilder Add(WebhookComponentKind kind, Type implementationType, string codeName, string? displayName)
    {
        var descriptor = WebhookComponentRegistry.CreateDescriptor(kind, implementationType, codeName, displayName);

        bool duplicate = Services.Any(s =>
            s.ServiceType == typeof(WebhookComponentDescriptor)
            && s.ImplementationInstance is WebhookComponentDescriptor existing
            && existing.Kind == kind
            && string.Equals(existing.CodeName, codeName, StringComparison.OrdinalIgnoreCase));
        if (duplicate)
        {
            throw new ArgumentException(WebhookComponentRegistry.DuplicateMessage(kind, codeName), nameof(codeName));
        }

        Services.AddSingleton(descriptor);
        Services.TryAddTransient(implementationType);

        return this;
    }
}
