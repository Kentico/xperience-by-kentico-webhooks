using Microsoft.Extensions.Configuration;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Transport;

/// <summary>
/// The Azure storage account Xperience is configured with: the <c>CMSAzure*</c> keys that
/// <c>Kentico.Xperience.AzureStorage</c> <c>AccountInfo.CurrentAccount</c> reads (set automatically in SaaS).
/// </summary>
/// <param name="AccountName"><c>CMSAzureAccountName</c>.</param>
/// <param name="SharedKey"><c>CMSAzureSharedKey</c>. Never logged.</param>
/// <param name="QueueEndpoint"><c>CMSAzureQueueEndPoint</c>, or the public endpoint of the account.</param>
/// <param name="BlobEndpoint"><c>CMSAzureBlobEndPoint</c>, or the public endpoint of the account.</param>
public sealed record AzureStorageAccountSettings(string AccountName, string SharedKey, Uri QueueEndpoint, Uri BlobEndpoint)
{
    /// <summary>Configuration key of the account name.</summary>
    public const string ACCOUNT_NAME_KEY = "CMSAzureAccountName";

    /// <summary>Configuration key of the shared key.</summary>
    public const string SHARED_KEY_KEY = "CMSAzureSharedKey";

    /// <summary>Configuration key of the queue endpoint.</summary>
    public const string QUEUE_ENDPOINT_KEY = "CMSAzureQueueEndPoint";

    /// <summary>Configuration key of the blob endpoint.</summary>
    public const string BLOB_ENDPOINT_KEY = "CMSAzureBlobEndPoint";

    /// <summary>
    /// Reads the account from configuration; <see langword="null"/> when the account name or shared key is missing.
    /// </summary>
    public static AzureStorageAccountSettings? FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        string? name = configuration[ACCOUNT_NAME_KEY];
        string? key = configuration[SHARED_KEY_KEY];
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(key))
        {
            return null;
        }

        name = name.Trim();

        return new AzureStorageAccountSettings(
            name,
            key.Trim(),
            Endpoint(configuration[QUEUE_ENDPOINT_KEY], $"https://{name}.queue.core.windows.net"),
            Endpoint(configuration[BLOB_ENDPOINT_KEY], $"https://{name}.blob.core.windows.net"));
    }

    private static Uri Endpoint(string? configured, string fallback) =>
        new((string.IsNullOrWhiteSpace(configured) ? fallback : configured.Trim()).TrimEnd('/'));

    /// <inheritdoc />
    public override string ToString() => $"{AccountName} ({QueueEndpoint})";
}
