using CMS.DataEngine;
using CMS.Helpers;

using Kentico.Xperience.Labs.Webhooks.Admin.Components;
using Kentico.Xperience.Labs.Webhooks.Admin.Data;
using Kentico.Xperience.Labs.Webhooks.Admin.Security;

using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Incoming.Pipeline;

/// <summary>
/// What the endpoint and the worker need of an incoming webhook, with secrets decrypted. Cached in memory only.
/// </summary>
internal sealed record IncomingWebhookDefinition
{
    public required int Id { get; init; }

    public required Guid Guid { get; init; }

    public required string CodeName { get; init; }

    public required string Name { get; init; }

    /// <summary>
    /// Enabled, and enabled in this environment (D10).
    /// </summary>
    public required bool EnabledHere { get; init; }

    public required string ProcessorCodeName { get; init; }

    public required WebhookProcessingMode ProcessingMode { get; init; }

    public required WebhookAuthType AuthType { get; init; }

    /// <summary>
    /// Decrypted current signing secret; <see langword="null"/> when none is set or it cannot be decrypted.
    /// </summary>
    public string? SigningSecret { get; init; }

    public string? SigningSecretPrevious { get; init; }

    public DateTime? SigningSecretPreviousExpiresWhen { get; init; }

    /// <summary>
    /// A signing secret is stored but cannot be decrypted with this environment's key.
    /// </summary>
    public bool SigningSecretUndecryptable { get; init; }

    public string? ApiKeyHash { get; init; }

    public string? ApiKeyHashPrevious { get; init; }

    public DateTime? ApiKeyPreviousExpiresWhen { get; init; }

    /// <summary>
    /// Header that carries the API key (never empty).
    /// </summary>
    public string ApiKeyHeaderName { get; init; } = DEFAULT_API_KEY_HEADER;

    /// <summary>
    /// Parsed allowlist; <see langword="null"/> when the stored text is invalid (every address is then refused).
    /// </summary>
    public IpAllowlist? IpAllowlist { get; init; }

    /// <summary>
    /// Requests per minute; 0 uses the configured default.
    /// </summary>
    public int RateLimitPerMinute { get; init; }

    /// <summary>
    /// Largest body; 0 uses the configured default.
    /// </summary>
    public int MaxPayloadBytes { get; init; }

    public string? SettingsJson { get; init; }

    public const string DEFAULT_API_KEY_HEADER = "X-Api-Key";

    public WebhookReference Reference => new(Id, Guid, CodeName, Name);

    /// <summary>
    /// Signing secrets accepted at <paramref name="now"/>: the current one, plus the previous one until it expires.
    /// </summary>
    public IReadOnlyList<string> ActiveSigningSecrets(DateTime now)
    {
        var result = new List<string>(2);
        if (!string.IsNullOrEmpty(SigningSecret))
        {
            result.Add(SigningSecret);
        }
        if (!string.IsNullOrEmpty(SigningSecretPrevious) && SigningSecretPreviousExpiresWhen is { } expires && expires > now)
        {
            result.Add(SigningSecretPrevious);
        }

        return result;
    }

    /// <summary>
    /// API key hashes accepted at <paramref name="now"/>.
    /// </summary>
    public IReadOnlyList<string> ActiveApiKeyHashes(DateTime now)
    {
        var result = new List<string>(2);
        if (!string.IsNullOrEmpty(ApiKeyHash))
        {
            result.Add(ApiKeyHash);
        }
        if (!string.IsNullOrEmpty(ApiKeyHashPrevious) && ApiKeyPreviousExpiresWhen is { } expires && expires > now)
        {
            result.Add(ApiKeyHashPrevious);
        }

        return result;
    }

    public int EffectiveRateLimit(WebhookIncomingOptions options) =>
        RateLimitPerMinute > 0 ? RateLimitPerMinute : options.DefaultRateLimitPerMinute;

    public int EffectiveMaxPayloadBytes(WebhookIncomingOptions options) =>
        MaxPayloadBytes > 0 ? MaxPayloadBytes : options.MaxPayloadBytes;

    public static IncomingWebhookDefinition FromInfo(IncomingWebhookInfo info, IWebhookSecretProtector protector, string? environmentName)
    {
        ArgumentNullException.ThrowIfNull(info);
        ArgumentNullException.ThrowIfNull(protector);

        string? signing = Decrypt(protector, info.IncomingWebhookSigningSecret, WebhookSecretContext.For(info, nameof(IncomingWebhookInfo.IncomingWebhookSigningSecret)), out bool undecryptable);
        string? previous = Decrypt(protector, info.IncomingWebhookSigningSecretPrevious, WebhookSecretContext.For(info, nameof(IncomingWebhookInfo.IncomingWebhookSigningSecretPrevious)), out _);

        return new IncomingWebhookDefinition
        {
            Id = info.IncomingWebhookID,
            Guid = info.IncomingWebhookGUID,
            CodeName = info.IncomingWebhookCodeName,
            Name = info.IncomingWebhookName,
            EnabledHere = info.IncomingWebhookEnabled
                && !string.IsNullOrEmpty(info.IncomingWebhookEnabledEnvironment)
                && string.Equals(info.IncomingWebhookEnabledEnvironment, environmentName, StringComparison.OrdinalIgnoreCase),
            ProcessorCodeName = info.IncomingWebhookProcessorCodeName,
            ProcessingMode = Enum.TryParse<WebhookProcessingMode>(info.IncomingWebhookProcessingMode, true, out var mode) ? mode : WebhookProcessingMode.Queued,
            AuthType = Enum.TryParse<WebhookAuthType>(info.IncomingWebhookAuthType, true, out var auth) ? auth : WebhookAuthType.StandardWebhooks,
            SigningSecret = signing,
            SigningSecretUndecryptable = undecryptable,
            SigningSecretPrevious = previous,
            SigningSecretPreviousExpiresWhen = NullIfZero(info.IncomingWebhookSigningSecretPreviousExpiresWhen),
            ApiKeyHash = NullIfEmpty(info.IncomingWebhookApiKeyHash),
            ApiKeyHashPrevious = NullIfEmpty(info.IncomingWebhookApiKeyHashPrevious),
            ApiKeyPreviousExpiresWhen = NullIfZero(info.IncomingWebhookApiKeyPreviousExpiresWhen),
            ApiKeyHeaderName = string.IsNullOrWhiteSpace(info.IncomingWebhookApiKeyHeaderName) ? DEFAULT_API_KEY_HEADER : info.IncomingWebhookApiKeyHeaderName.Trim(),
            IpAllowlist = IpAllowlist.TryParse(info.IncomingWebhookIpAllowlist, out var allowlist, out _) ? allowlist : null,
            RateLimitPerMinute = Math.Max(0, info.IncomingWebhookRateLimitPerMinute),
            MaxPayloadBytes = Math.Max(0, info.IncomingWebhookMaxPayloadBytes),
            SettingsJson = NullIfEmpty(info.IncomingWebhookSettingsJson),
        };
    }

    private static string? Decrypt(IWebhookSecretProtector protector, string? stored, WebhookSecretContext context, out bool undecryptable)
    {
        undecryptable = false;
        if (string.IsNullOrEmpty(stored))
        {
            return null;
        }
        if (protector.TryUnprotect(stored, context, out string? plain))
        {
            return plain;
        }

        undecryptable = true;
        return null;
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;

    private static DateTime? NullIfZero(DateTime value) => value == DateTime.MinValue || value == DateTimeHelper.ZERO_TIME ? null : value;
}

/// <summary>
/// Incoming webhooks by GUID, cached until any incoming webhook changes.
/// </summary>
internal interface IIncomingWebhookCache
{
    public IncomingWebhookDefinition? Find(Guid webhookGuid);
}

internal sealed class IncomingWebhookCache(
    IInfoProvider<IncomingWebhookInfo> provider,
    IProgressiveCache cache,
    IWebhookSecretProtector protector,
    IOptionsMonitor<KenticoLabsWebhooksOptions> options) : IIncomingWebhookCache
{
    private const int CACHE_MINUTES = 10;

    public IncomingWebhookDefinition? Find(Guid webhookGuid)
    {
        var all = cache.Load(
            settings =>
            {
                settings.CacheDependency = CacheHelper.GetCacheDependency($"{IncomingWebhookInfo.OBJECT_TYPE}|all");
                return Load();
            },
            new CacheSettings(CACHE_MINUTES, nameof(IncomingWebhookCache), options.CurrentValue.EnvironmentName));

        return all.GetValueOrDefault(webhookGuid);
    }

    private Dictionary<Guid, IncomingWebhookDefinition> Load()
    {
        string? environment = options.CurrentValue.EnvironmentName;

        return provider.Get()
            .GetEnumerableTypedResult()
            .Select(i => IncomingWebhookDefinition.FromInfo(i, protector, environment))
            .ToDictionary(d => d.Guid);
    }
}
