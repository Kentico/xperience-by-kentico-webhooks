using CMS.Base;
using CMS.ContentEngine;
using CMS.Websites;

using Kentico.Xperience.Labs.Webhooks.Admin.ChangeHistory;
using Kentico.Xperience.Labs.Webhooks.Admin.Components;
using Kentico.Xperience.Labs.Webhooks.Admin.Data;
using Kentico.Xperience.Labs.Webhooks.Admin.Incoming;
using Kentico.Xperience.Labs.Webhooks.Admin.Incoming.Pipeline;
using Kentico.Xperience.Labs.Webhooks.Admin.Logging;
using Kentico.Xperience.Labs.Webhooks.Admin.Operations;
using Kentico.Xperience.Labs.Webhooks.Admin.Outgoing;
using Kentico.Xperience.Labs.Webhooks.Admin.Outgoing.Delivery;
using Kentico.Xperience.Labs.Webhooks.Admin.Outgoing.Events;
using Kentico.Xperience.Labs.Webhooks.Admin.Security;
using Kentico.Xperience.Labs.Webhooks.Admin.Transport;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Labs.Webhooks.Admin;

/// <summary>
/// Registration of Xperience by Kentico Labs: Webhooks.
/// </summary>
public static class KenticoLabsWebhooksServiceCollectionExtensions
{
    /// <summary>
    /// Registers the webhooks services. Options are bound from the <c>KenticoLabsWebhooks</c> configuration section,
    /// then <paramref name="configure"/> runs; they are validated at startup.
    /// </summary>
    /// <param name="services">Service collection.</param>
    /// <param name="configure">Optional changes to the options.</param>
    /// <returns>A builder to register processors and transformers.</returns>
    /// <example>
    /// <code>
    /// builder.Services.AddKenticoLabsWebhooks(o => o.Transport = WebhookTransport.Auto)
    ///     .AddIncomingProcessor&lt;CrmLeadProcessor&gt;("acme.crm-lead", "CRM lead")
    ///     .AddOutgoingTransformer&lt;SlackTransformer&gt;("acme.slack", "Slack message");
    /// </code>
    /// </example>
    public static IKenticoLabsWebhooksBuilder AddKenticoLabsWebhooks(this IServiceCollection services, Action<KenticoLabsWebhooksOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        var builder = new KenticoLabsWebhooksBuilder(services);
        bool alreadyAdded = services.Any(s => s.ServiceType == typeof(WebhooksModuleInstaller));

        var options = services.AddOptions<KenticoLabsWebhooksOptions>();
        if (!alreadyAdded)
        {
            // Binding first, so the callback (this and later calls) overrides configuration.
            options
                .BindConfiguration(KenticoLabsWebhooksOptions.SECTION_NAME)
                .ValidateOnStart();
        }
        if (configure is not null)
        {
            options.Configure(configure);
        }
        if (alreadyAdded)
        {
            return builder;
        }
        services.AddSingleton<IPostConfigureOptions<KenticoLabsWebhooksOptions>, KenticoLabsWebhooksPostConfigure>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<KenticoLabsWebhooksOptions>, KenticoLabsWebhooksOptionsValidator>());

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IWebhooksEventLogger, WebhooksEventLogger>();
        services.TryAddSingleton<IWebhookComponentRegistry, WebhookComponentRegistry>();
        services.TryAddSingleton<IWebhookSecretProtector, WebhookSecretProtector>();
        services.TryAddSingleton<IWebhookHostResolver, DnsWebhookHostResolver>();
        services.TryAddSingleton<IWebhookTargetUrlValidator, WebhookTargetUrlValidator>();
        services.TryAddSingleton<IWebhookChangeUserAccessor, MembershipWebhookChangeUserAccessor>();
        services.TryAddSingleton<WebhookChangeHistoryRecorder>();
        services.TryAddSingleton<WebhooksModuleInstaller>();
        services.TryAddSingleton<WebhookSecretManager>();

        AddTransport(services);
        AddOutgoing(services);
        AddIncoming(services);
        AddOperations(services);

        builder
            .AddIncomingProcessor<LogWebhookProcessor>(LogWebhookProcessor.CODE_NAME, LogWebhookProcessor.DISPLAY_NAME)
            .AddOutgoingTransformer<PassthroughWebhookTransformer>(PassthroughWebhookTransformer.CODE_NAME, PassthroughWebhookTransformer.DISPLAY_NAME);

        return builder;
    }

    // Outbox and inbox come from the configured transport unless the application registered its own (Custom).
    private static void AddTransport(IServiceCollection services)
    {
        services.TryAddSingleton<WebhooksRuntimeState>();
        services.TryAddSingleton<WebhookTransportProvider>();
        services.TryAddSingleton(sp => sp.GetRequiredService<WebhookTransportProvider>().CreateOutbox());
        services.TryAddSingleton(sp => sp.GetRequiredService<WebhookTransportProvider>().CreateInbox());
        services.TryAddSingleton<IWebhookCallLogWriter, WebhookCallLogWriter>();
    }

    private static void AddIncoming(IServiceCollection services)
    {
        services.TryAddSingleton<IIncomingWebhookCache, IncomingWebhookCache>();
        services.TryAddSingleton<IIncomingWebhookRateLimiter, IncomingWebhookRateLimiter>();
        services.TryAddSingleton<IIncomingClientRateLimiter, IncomingClientRateLimiter>();
        services.TryAddSingleton<IncomingRejectLogThrottle>();
        services.TryAddSingleton<IIncomingWebhookStore, IncomingWebhookStore>();
        services.TryAddSingleton<IncomingWebhookInFlight>();
        services.TryAddSingleton<IIncomingWebhookProcessorRunner, IncomingWebhookProcessorRunner>();
        services.TryAddSingleton<IIncomingPayloadStore, IncomingPayloadStore>();
        services.TryAddSingleton<IncomingWebhookRequestHandler>();
        services.TryAddSingleton<IncomingWebhookQueueProcessor>();
        services.TryAddSingleton<IncomingWebhookEndpointState>();
        services.AddHostedService<IncomingWebhookWorker>();
    }

    // Administration and maintenance: dashboard, call log actions, test console, notifications, scheduled task.
    private static void AddOperations(IServiceCollection services)
    {
        services.TryAddSingleton<WebhooksOperationsInstaller>();
        services.TryAddSingleton<WebhookAdminLinks>();
        services.TryAddSingleton<IWebhookBlockedNotifier, WebhookBlockedNotifier>();
        services.TryAddSingleton<WebhookMaintenanceService>();
        services.TryAddSingleton<WebhookDeadLetterService>();
        services.TryAddSingleton<WebhookDashboardService>();
        services.TryAddSingleton<WebhookTestConsoleService>();
        services.TryAddSingleton<UIPages.CallLog.WebhookCallLogNames>();
    }

    private static void AddOutgoing(IServiceCollection services)
    {
        services.AddHttpContextAccessor();

        // Event sources and buffer
        services.TryAddSingleton<IOutgoingSubscriptionCache, OutgoingSubscriptionCache>();
        services.TryAddSingleton<WebhookDropList>();
        services.TryAddSingleton<IWebhookDeliveryBuffer, ThreadQueueWebhookDeliveryBuffer>();
        services.TryAddSingleton<IWebhookEventDispatcher, WebhookEventDispatcher>();
        services.TryAddSingleton<IWebhookEventPublisher, WebhookEventPublisher>();
        services.TryAddSingleton<ContentItemLookup>();
        services.TryAddSingleton<ObjectEventSource>();
        services.TryAddSingleton<FormEventSource>();
        services.TryAddSingleton<WorkflowEventSource>();
        services.AddEventHandler<AfterPublishContentItemEvent, ContentItemEventHandlers>();
        services.AddEventHandler<AfterUnpublishContentItemEvent, ContentItemEventHandlers>();
        services.AddEventHandler<AfterDeleteContentItemEvent, ContentItemEventHandlers>();
        services.AddEventHandler<AfterPublishWebPageEvent, WebPageEventHandlers>();
        services.AddEventHandler<AfterUnpublishWebPageEvent, WebPageEventHandlers>();
        services.AddEventHandler<AfterDeleteWebPageEvent, WebPageEventHandlers>();

        // Storage, sender, and operations
        services.TryAddSingleton<WebhookDeliveryStore>();
        services.TryAddSingleton<WebhookDeliveryWriter>();
        services.TryAddSingleton<IWebhookRequestSender, WebhookRequestSender>();
        services.TryAddSingleton<WebhookDeliveryProcessor>();
        services.TryAddSingleton<IWebhookDeliveryService, WebhookDeliveryService>();
        services.TryAddSingleton<WebhookControlSignals>();
        services.TryAddSingleton<IWebhookControlSignals>(sp => sp.GetRequiredService<WebhookControlSignals>());
        services.TryAddSingleton<OutgoingWebhookLifecycleHandler>();
        services.AddHostedService<WebhookDeliverySender>();
        // No client-wide timeout: the sender applies each webhook's own timeout per request (the default 100 s would cap it).
        services.AddHttpClient(WebhookRequestSender.HTTP_CLIENT_NAME)
            .ConfigureHttpClient(client => client.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(WebhookHttpHandler.Create);
    }
}

/// <summary>
/// Fills unset collections with defaults and the environment name from the host.
/// </summary>
internal sealed class KenticoLabsWebhooksPostConfigure(IHostEnvironment? hostEnvironment = null) : IPostConfigureOptions<KenticoLabsWebhooksOptions>
{
    public void PostConfigure(string? name, KenticoLabsWebhooksOptions options)
    {
        options.AllowedTargetHosts ??= [];
        options.AllowedObjectTypes ??= [.. KenticoLabsWebhooksOptions.DefaultAllowedObjectTypes];
        options.Incoming.DeliveryIdHeaders ??= [.. WebhookIncomingOptions.DefaultDeliveryIdHeaders];

        if (string.IsNullOrWhiteSpace(options.EnvironmentName))
        {
            options.EnvironmentName = hostEnvironment?.EnvironmentName ?? Environments.Production;
        }
    }
}
