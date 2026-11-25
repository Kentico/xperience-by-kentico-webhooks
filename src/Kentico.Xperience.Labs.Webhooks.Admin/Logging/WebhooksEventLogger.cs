using CMS.Core;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Logging;

/// <summary>
/// Writes event log entries with source <see cref="WebhooksEventLogger.SOURCE"/>. Never pass secret values.
/// </summary>
internal interface IWebhooksEventLogger
{
    public void LogInformation(string eventCode, string description);

    public void LogWarning(string eventCode, string description);

    public void LogError(string eventCode, string description);

    public void LogException(string eventCode, Exception exception, string? description = null);
}

/// <summary>
/// <see cref="IWebhooksEventLogger"/> over <see cref="IEventLogService"/>.
/// </summary>
internal sealed class WebhooksEventLogger(IEventLogService eventLogService) : IWebhooksEventLogger
{
    /// <summary>
    /// Event log source of every entry the library writes.
    /// </summary>
    public const string SOURCE = "KenticoLabsWebhooks";

    public void LogInformation(string eventCode, string description) =>
        eventLogService.LogInformation(SOURCE, eventCode, description);

    public void LogWarning(string eventCode, string description) =>
        eventLogService.LogWarning(SOURCE, eventCode, description);

    public void LogError(string eventCode, string description) =>
        eventLogService.LogError(SOURCE, eventCode, description);

    public void LogException(string eventCode, Exception exception, string? description = null) =>
        eventLogService.LogException(SOURCE, eventCode, exception, description ?? string.Empty);
}
