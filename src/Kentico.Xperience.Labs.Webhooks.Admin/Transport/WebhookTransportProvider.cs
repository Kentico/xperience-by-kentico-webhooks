using Kentico.Xperience.Labs.Webhooks.Admin.Logging;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Transport;

/// <summary>
/// The transport in use.
/// </summary>
/// <param name="Configured">The configured value of <see cref="KenticoLabsWebhooksOptions.Transport"/>.</param>
/// <param name="Effective">The transport in use; never <see cref="WebhookTransport.Auto"/>.</param>
/// <param name="Reason">Why it was chosen, for the event log and dashboard.</param>
public sealed record WebhookTransportResolution(WebhookTransport Configured, WebhookTransport Effective, string Reason)
{
    /// <summary>
    /// <see cref="WebhookTransport.Auto"/> chose the database because no storage account is configured.
    /// </summary>
    public bool IsAutoFallback => Configured == WebhookTransport.Auto && Effective == WebhookTransport.Database;
}

/// <summary>
/// Chooses the transport (pure).
/// </summary>
internal static class WebhookTransportResolver
{
    public static WebhookTransportResolution Resolve(WebhookTransport configured, bool storageAccountConfigured) =>
        configured switch
        {
            WebhookTransport.Auto when storageAccountConfigured =>
                new(configured, WebhookTransport.AzureStorageQueue, "Auto: an Azure storage account is configured (CMSAzureAccountName, CMSAzureSharedKey)."),
            WebhookTransport.Auto =>
                new(configured, WebhookTransport.Database, "Auto: no Azure storage account is configured (CMSAzureAccountName, CMSAzureSharedKey), so the database table is used."),
            WebhookTransport.AzureStorageQueue when storageAccountConfigured =>
                new(configured, WebhookTransport.AzureStorageQueue, "Configured: AzureStorageQueue."),
            WebhookTransport.AzureStorageQueue =>
                throw new InvalidOperationException(
                    $"{KenticoLabsWebhooksOptions.SECTION_NAME}:{nameof(KenticoLabsWebhooksOptions.Transport)} is AzureStorageQueue, but no Azure storage account is configured. Set {AzureStorageAccountSettings.ACCOUNT_NAME_KEY} and {AzureStorageAccountSettings.SHARED_KEY_KEY} (and {AzureStorageAccountSettings.QUEUE_ENDPOINT_KEY} for a non-default endpoint), or use Auto or Database."),
            WebhookTransport.Database =>
                new(configured, WebhookTransport.Database, "Configured: Database."),
            WebhookTransport.Custom =>
                new(configured, WebhookTransport.Custom, "Configured: Custom (application-registered IWebhookOutbox and IWebhookInbox)."),
            _ => throw new InvalidOperationException($"Unknown transport '{configured}'."),
        };
}

/// <summary>
/// Resolves the transport once, creates the built-in outbox and inbox, and prepares the queues at startup.
/// </summary>
internal sealed class WebhookTransportProvider(
    IOptions<KenticoLabsWebhooksOptions> options,
    IConfiguration configuration,
    TimeProvider timeProvider,
    IWebhooksEventLogger logger,
    IServiceProvider services)
{
    private readonly Lazy<WebhookTransportResolution> resolution = new(() =>
        WebhookTransportResolver.Resolve(options.Value.Transport, AzureStorageAccountSettings.FromConfiguration(configuration) is not null));

    private readonly Lazy<AzureStorageQueueClientFactory?> azure = new(() =>
        AzureStorageAccountSettings.FromConfiguration(configuration) is { } account ? new AzureStorageQueueClientFactory(account) : null);

    public WebhookQueueNames Names { get; } = new(options.Value.QueueNamePrefix);

    /// <summary>
    /// The transport in use. Throws when <see cref="WebhookTransport.AzureStorageQueue"/> is configured without a storage account.
    /// </summary>
    public WebhookTransportResolution Resolution => resolution.Value;

    public IWebhookOutbox CreateOutbox() => Resolution.Effective switch
    {
        WebhookTransport.AzureStorageQueue => new AzureStorageWebhookOutbox(azure.Value!, Names.Outgoing, timeProvider),
        WebhookTransport.Database => new DatabaseWebhookOutbox(Names.Outgoing, timeProvider),
        WebhookTransport.Auto or WebhookTransport.Custom or _ => throw CustomMissing(nameof(IWebhookOutbox)),
    };

    public IWebhookInbox CreateInbox() => Resolution.Effective switch
    {
        WebhookTransport.AzureStorageQueue => new AzureStorageWebhookInbox(azure.Value!, Names.Incoming, timeProvider),
        WebhookTransport.Database => new DatabaseWebhookInbox(Names.Incoming, timeProvider),
        WebhookTransport.Auto or WebhookTransport.Custom or _ => throw CustomMissing(nameof(IWebhookInbox)),
    };

    /// <summary>
    /// Blob container client for large incoming bodies; <see langword="null"/> unless the Azure transport is used.
    /// </summary>
    public Azure.Storage.Blobs.BlobContainerClient? GetIncomingBlobContainer() =>
        Resolution.Effective == WebhookTransport.AzureStorageQueue ? azure.Value?.GetBlobContainer(Names.IncomingBlobContainer) : null;

    /// <summary>
    /// Resolves the transport, writes it to the event log, and creates the Azure queues and blob container.
    /// Throws when the transport cannot work (Azure without a storage account, Custom without registrations).
    /// </summary>
    public void Initialize()
    {
        var current = Resolution;
        logger.LogInformation("TRANSPORT", $"Webhooks use the {current.Effective} transport. {current.Reason}");

        // Resolving fails fast for Custom without registrations.
        var outbox = services.GetRequiredService<IWebhookOutbox>();
        var inbox = services.GetRequiredService<IWebhookInbox>();

        if (current.Effective != WebhookTransport.AzureStorageQueue)
        {
            return;
        }

        try
        {
            var tasks = new List<Task>();
            if (outbox is AzureStorageWebhookQueue azureOutbox)
            {
                tasks.Add(azureOutbox.EnsureCreatedAsync());
            }
            if (inbox is AzureStorageWebhookQueue azureInbox)
            {
                tasks.Add(azureInbox.EnsureCreatedAsync());
            }
            if (GetIncomingBlobContainer() is { } container)
            {
                tasks.Add(container.CreateIfNotExistsAsync());
            }

            Task.WhenAll(tasks).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            if (current.Configured == WebhookTransport.AzureStorageQueue)
            {
                throw new InvalidOperationException($"Could not create the webhook queues in Azure storage account {azure.Value}.", ex);
            }

            // Auto: queues are created again on first use.
            logger.LogException("TRANSPORT_INIT_FAILED", ex, $"Could not create the webhook queues in Azure storage account {azure.Value}; they are created on first use.");
        }
    }

    private static InvalidOperationException CustomMissing(string service) =>
        new($"{KenticoLabsWebhooksOptions.SECTION_NAME}:{nameof(KenticoLabsWebhooksOptions.Transport)} is Custom, but no {service} is registered. Register your implementation in the service collection.");
}
