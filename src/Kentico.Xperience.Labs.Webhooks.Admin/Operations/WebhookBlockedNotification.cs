using System.Globalization;

using CMS.EmailEngine;
using CMS.Membership;
using CMS.Notifications;

using Kentico.Xperience.Labs.Webhooks.Admin.Data;
using Kentico.Xperience.Labs.Webhooks.Admin.Logging;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Operations;

/// <summary>
/// Placeholders of the "Webhook blocked" notification (<see cref="NotificationEmailName"/>), registered with
/// <see cref="NotificationEmailPlaceholderConfigurationStore"/> so administrators can use them in the Notifications application.
/// </summary>
public sealed class WebhookBlockedNotificationPlaceholders : INotificationEmailPlaceholdersByCodeName
{
    /// <summary>
    /// Code name of the notification.
    /// </summary>
    public const string NOTIFICATION_NAME = "KenticoLabsWebhooks_WebhookBlocked";

    /// <inheritdoc />
    public string NotificationEmailName => NOTIFICATION_NAME;

    /// <summary>Webhook display name.</summary>
    [PlaceholderRequired]
    [PlaceholderDescription("Name of the blocked outgoing webhook.")]
    public string WebhookName { get; set; } = string.Empty;

    /// <summary>Webhook code name.</summary>
    [PlaceholderDescription("Code name of the blocked outgoing webhook.")]
    public string WebhookCodeName { get; set; } = string.Empty;

    /// <summary>ID of the delivery that failed its last attempt.</summary>
    [PlaceholderDescription("ID of the delivery that failed its last attempt.")]
    public string FailedDeliveryId { get; set; } = string.Empty;

    /// <summary>Message ID (webhook-id) of the failed delivery.</summary>
    [PlaceholderDescription("Message ID (webhook-id header) of the failed delivery.")]
    public string MessageId { get; set; } = string.Empty;

    /// <summary>Error of the last attempt.</summary>
    [PlaceholderDescription("Error of the last attempt.")]
    public string LastError { get; set; } = string.Empty;

    /// <summary>Attempts made.</summary>
    [PlaceholderDescription("Number of attempts made.")]
    public string AttemptCount { get; set; } = string.Empty;

    // Links are not HTML encoded: they are built only by WebhookAdminLinks from a validated host name, a fixed path, and
    // numeric IDs, so they never contain characters that need encoding. Empty when SystemEmailOptions.ServiceDomain is not set.

    /// <summary>Link to the call log entry of the last attempt.</summary>
    [PlaceholderDescription("Link to the call log entry of the last attempt, where the delivery can be replayed or skipped. Empty when the service domain for system emails is not set.")]
    [PlaceholderDisableHtmlEncoding]
    public string CallLogUrl { get; set; } = string.Empty;

    /// <summary>Link to the webhook.</summary>
    [PlaceholderDescription("Link to the webhook in the Webhooks (Labs) application. Empty when the service domain for system emails is not set.")]
    [PlaceholderDisableHtmlEncoding]
    public string WebhookUrl { get; set; } = string.Empty;
}

/// <summary>
/// Details of a webhook that just became Blocked.
/// </summary>
internal sealed record WebhookBlockedEvent(int WebhookId, string WebhookName, string WebhookCodeName, string NotifyUserGuidsJson, int DeliveryId, string MessageId, string? LastError, int AttemptCount, int CallLogId);

/// <summary>
/// Sends the "Webhook blocked" notification to the users selected on the webhook's Notifications tab.
/// </summary>
internal interface IWebhookBlockedNotifier
{
    /// <summary>
    /// Sends one email per selected user. Never throws; failures go to the event log. Returns the number of emails queued.
    /// </summary>
    public Task<int> NotifyAsync(WebhookBlockedEvent blocked, CancellationToken cancellationToken);
}

internal sealed class WebhookBlockedNotifier(
    INotificationEmailMessageProvider messageProvider,
    IEmailService emailService,
    IUserInfoProvider userProvider,
    WebhookAdminLinks links,
    IWebhooksEventLogger logger) : IWebhookBlockedNotifier
{
    public async Task<int> NotifyAsync(WebhookBlockedEvent blocked, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(blocked);

        var userGuids = WebhookCodeNameList.Parse(blocked.NotifyUserGuidsJson)
            .Select(value => Guid.TryParse(value, out var guid) ? guid : Guid.Empty)
            .Where(guid => guid != Guid.Empty)
            .ToList();
        if (userGuids.Count == 0)
        {
            return 0;
        }

        var placeholders = CreatePlaceholders(blocked, links);
        int sent = 0;
        foreach (var userGuid in userGuids)
        {
            try
            {
                var user = (await userProvider.Get().WhereEquals(nameof(UserInfo.UserGUID), userGuid).TopN(1).GetEnumerableTypedResultAsync(cancellationToken: cancellationToken)).FirstOrDefault();
                if (user is null || !user.UserEnabled || string.IsNullOrEmpty(user.Email))
                {
                    continue;
                }

                var message = await messageProvider.CreateEmailMessage(WebhookBlockedNotificationPlaceholders.NOTIFICATION_NAME, user.UserID, placeholders, cancellationToken);
                await emailService.SendEmail(message);
                sent++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogException("NOTIFICATION_FAILED", ex, $"Could not send the '{WebhookBlockedNotificationPlaceholders.NOTIFICATION_NAME}' notification for outgoing webhook '{blocked.WebhookName}' to user {userGuid}.");
            }
        }

        return sent;
    }

    internal static WebhookBlockedNotificationPlaceholders CreatePlaceholders(WebhookBlockedEvent blocked, WebhookAdminLinks links) => new()
    {
        WebhookName = blocked.WebhookName,
        WebhookCodeName = blocked.WebhookCodeName,
        FailedDeliveryId = blocked.DeliveryId.ToString(CultureInfo.InvariantCulture),
        MessageId = blocked.MessageId,
        LastError = string.IsNullOrEmpty(blocked.LastError) ? "(none)" : blocked.LastError,
        AttemptCount = blocked.AttemptCount.ToString(CultureInfo.InvariantCulture),
        CallLogUrl = blocked.CallLogId > 0 ? links.Absolute(WebhookAdminLinks.CallLogPath(blocked.CallLogId)) : string.Empty,
        WebhookUrl = links.Absolute(WebhookAdminLinks.OutgoingWebhookPath(blocked.WebhookId)),
    };
}
