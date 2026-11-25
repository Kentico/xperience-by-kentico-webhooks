using Microsoft.Extensions.Logging;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Logging;

/// <summary>
/// Writes log entries with category <see cref="WebhooksEventLogger.SOURCE"/> (the Source in the Xperience event log) and
/// the event code as the <see cref="EventId"/> name. Never pass secret values.
/// </summary>
internal interface IWebhooksEventLogger
{
    public void LogInformation(string eventCode, string description);

    public void LogWarning(string eventCode, string description);

    public void LogError(string eventCode, string description);

    public void LogException(string eventCode, Exception exception, string? description = null);
}

/// <summary>
/// <see cref="IWebhooksEventLogger"/> over <see cref="ILogger"/>. Xperience's <c>XperienceEventLog</c> logging provider
/// writes the entries to the event log: the category is the Source, the <see cref="EventId"/> name the Event code.
/// Information entries reach the event log only when the provider's log level for the category allows them
/// (<c>Logging:XperienceEventLog:LogLevel:KenticoLabsWebhooks</c>; the default <c>Kentico</c> prefix rule covers it).
/// </summary>
internal sealed class WebhooksEventLogger : IWebhooksEventLogger
{
    /// <summary>
    /// Logging category (event log Source) of every entry the library writes.
    /// </summary>
    public const string SOURCE = "KenticoLabsWebhooks";

    private readonly ILogger logger;

    public WebhooksEventLogger(ILoggerFactory loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(loggerFactory);

        logger = loggerFactory.CreateLogger(SOURCE);
    }

    public void LogInformation(string eventCode, string description) => Write(LogLevel.Information, eventCode, description, null);

    public void LogWarning(string eventCode, string description) => Write(LogLevel.Warning, eventCode, description, null);

    public void LogError(string eventCode, string description) => Write(LogLevel.Error, eventCode, description, null);

    public void LogException(string eventCode, Exception exception, string? description = null) =>
        Write(LogLevel.Error, eventCode, description ?? string.Empty, exception);

    // The description is the message as is, not a message template: braces in it are not placeholders.
    private void Write(LogLevel level, string eventCode, string description, Exception? exception) =>
        logger.Log(level, new EventId(0, eventCode), description, exception, static (state, _) => state);
}
