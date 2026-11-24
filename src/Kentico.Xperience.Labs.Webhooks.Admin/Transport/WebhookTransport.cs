namespace Kentico.Xperience.Labs.Webhooks.Admin.Transport;

/// <summary>
/// Durable queue used for outgoing deliveries and queued incoming calls.
/// </summary>
public enum WebhookTransport
{
    /// <summary>
    /// Azure Storage Queues when the <c>CMSAzure*</c> storage keys are configured, otherwise the database table.
    /// The chosen transport is written to the event log at startup.
    /// </summary>
    Auto = 0,

    /// <summary>
    /// Azure Storage Queues. Startup fails when no storage account is configured.
    /// </summary>
    AzureStorageQueue = 1,

    /// <summary>
    /// A table in the Xperience database.
    /// </summary>
    Database = 2,

    /// <summary>
    /// The application registers its own <see cref="IWebhookOutbox"/> and <see cref="IWebhookInbox"/>.
    /// </summary>
    Custom = 3,
}
