using CMS;
using CMS.Base;
using CMS.Core;
using CMS.DataEngine;
using CMS.Notifications;

using Kentico.Xperience.Labs.Webhooks.Admin;
using Kentico.Xperience.Labs.Webhooks.Admin.ChangeHistory;
using Kentico.Xperience.Labs.Webhooks.Admin.Data;
using Kentico.Xperience.Labs.Webhooks.Admin.Logging;
using Kentico.Xperience.Labs.Webhooks.Admin.Operations;
using Kentico.Xperience.Labs.Webhooks.Admin.Outgoing.Delivery;
using Kentico.Xperience.Labs.Webhooks.Admin.Outgoing.Events;
using Kentico.Xperience.Labs.Webhooks.Admin.Security;
using Kentico.Xperience.Labs.Webhooks.Admin.Transport;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

[assembly: RegisterModule(typeof(KenticoLabsWebhooksModule))]

namespace Kentico.Xperience.Labs.Webhooks.Admin;

/// <summary>
/// Runtime module: installs the data model at startup and records webhook changes.
/// Does nothing unless <c>AddKenticoLabsWebhooks</c> was called.
/// </summary>
internal sealed class KenticoLabsWebhooksModule : Module
{
    public const string MODULE_NAME = "Kentico.Xperience.Labs.Webhooks";

    private IServiceProvider services = null!;

    public KenticoLabsWebhooksModule()
        : base(MODULE_NAME)
    {
    }

    protected override void OnInit(ModuleInitParameters parameters)
    {
        base.OnInit(parameters);

        services = parameters.Services;
        if (services.GetService<WebhooksModuleInstaller>() is null)
        {
            return;
        }

        WebhookColumnDefaults.Register(services.GetRequiredService<TimeProvider>());
        services.GetRequiredService<WebhookChangeHistoryRecorder>().Register();

        // Outgoing event sources and webhook lifecycle (drop deliveries of disabled or deleted webhooks)
        WebhookDeliveryBufferWorker.FlushInterval = services.GetRequiredService<IOptions<KenticoLabsWebhooksOptions>>().Value.Buffer.FlushInterval;
        services.GetRequiredService<ObjectEventSource>().Register();
        services.GetRequiredService<FormEventSource>().Register();
        services.GetRequiredService<WorkflowEventSource>().Register();
        services.GetRequiredService<OutgoingWebhookLifecycleHandler>().Register();
        NotificationEmailPlaceholderConfigurationStore.Instance.TryAdd(new WebhookBlockedNotificationPlaceholders());

        ApplicationEvents.Initialized.Execute += OnApplicationInitialized;
    }

    private void OnApplicationInitialized(object? sender, EventArgs e)
    {
        var logger = services.GetRequiredService<IWebhooksEventLogger>();

        try
        {
            services.GetRequiredService<WebhooksModuleInstaller>().Install();
        }
        catch (Exception ex)
        {
            logger.LogException("INSTALL_FAILED", ex, "Could not install or update the Kentico Labs Webhooks module and classes.");
            throw;
        }

        try
        {
            // Not fatal: the notification and the scheduled task can be created by hand.
            services.GetRequiredService<WebhooksOperationsInstaller>().Install();
        }
        catch (Exception ex)
        {
            logger.LogException("INSTALL_OPERATIONS_FAILED", ex, "Could not create the 'Webhook blocked' notification or the maintenance scheduled task.");
        }

        if (services.GetRequiredService<IWebhookSecretProtector>().UsesFallbackKey)
        {
            logger.LogWarning(
                "SECRET_KEY_FALLBACK",
                $"{KenticoLabsWebhooksOptions.SECTION_NAME}:{nameof(KenticoLabsWebhooksOptions.SecretEncryptionKey)} is not set; webhook secrets are encrypted with a key derived from CMSHashStringSalt. Set a dedicated key (at least 32 characters) shared by every instance of the environment.");
        }

        // Fails startup when the configured transport cannot work (AzureStorageQueue without a storage account, Custom without registrations).
        services.GetRequiredService<WebhookTransportProvider>().Initialize();
        services.GetRequiredService<IWebFarmService>().RegisterTask<WebhookControlWebFarmTask>();
        services.GetRequiredService<WebhooksRuntimeState>().MarkReady();
    }
}
