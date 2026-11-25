using System.Globalization;

using CMS.DataEngine;
using CMS.Notifications;
using CMS.Scheduler;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Operations;

/// <summary>
/// Creates the "Webhook blocked" notification and the maintenance scheduled task configuration when they are missing.
/// Existing objects are never changed: administrators own their content and schedule.
/// </summary>
internal sealed class WebhooksOperationsInstaller(
    IInfoProvider<NotificationEmailInfo> notificationProvider,
    IInfoProvider<NotificationEmailTemplateInfo> templateProvider,
    IInfoProvider<ScheduledTaskConfigurationInfo> taskProvider,
    TimeProvider timeProvider)
{
    /// <summary>
    /// Code name of the scheduled task configuration.
    /// </summary>
    public const string TASK_NAME = "KenticoLabsWebhooks_Maintenance";

    /// <summary>
    /// Minutes between maintenance runs.
    /// </summary>
    public const int TASK_INTERVAL_MINUTES = 5;

    // Template of the built-in notifications ("General email template").
    internal const string GENERAL_TEMPLATE_NAME = "Kentico.General";

    // Fixed GUIDs so every environment creates the same objects (CI/CD repositories match).
    private static readonly Guid notificationGuid = new("6f1c2a77-5b0e-4f2b-9a51-8f6f2e1d0b01");
    private static readonly Guid taskGuid = new("6f1c2a77-5b0e-4f2b-9a51-8f6f2e1d0b02");

    internal const string NOTIFICATION_SUBJECT = "Webhook {{WebhookName}} is blocked";

    internal const string NOTIFICATION_CONTENT =
        "<p>Hi,</p>"
        + "<p>The outgoing webhook <strong>{{WebhookName}}</strong> ({{WebhookCodeName}}) is blocked: delivery {{FailedDeliveryId}} ({{MessageId}}) failed its last attempt ({{AttemptCount}} attempts).</p>"
        + "<p>Last error: {{LastError}}</p>"
        + "<p>Later events are held until an administrator replays or skips the delivery: <a href=\"{{CallLogUrl}}\">open the call log entry</a>.</p>"
        + "<p>Webhook: <a href=\"{{WebhookUrl}}\">{{WebhookName}}</a></p>";

    public void Install()
    {
        InstallNotification();
        InstallScheduledTask();
    }

    private void InstallNotification()
    {
        if (notificationProvider.Get().WhereEquals(nameof(NotificationEmailInfo.NotificationEmailName), WebhookBlockedNotificationPlaceholders.NOTIFICATION_NAME).Count > 0)
        {
            return;
        }

        var template = templateProvider.Get().WhereEquals(nameof(NotificationEmailTemplateInfo.NotificationEmailTemplateName), GENERAL_TEMPLATE_NAME).TopN(1).FirstOrDefault()
            ?? templateProvider.Get().TopN(1).FirstOrDefault();
        if (template is null)
        {
            // No notification template in the database; the notification can be created in the Notifications application.
            return;
        }

        notificationProvider.Set(new NotificationEmailInfo
        {
            NotificationEmailGUID = notificationGuid,
            NotificationEmailName = WebhookBlockedNotificationPlaceholders.NOTIFICATION_NAME,
            NotificationEmailDisplayName = "Webhook blocked",
            NotificationEmailDescription = "Sent by Xperience by Kentico Labs: Webhooks to the users selected on an outgoing webhook's Notifications tab when a delivery fails its last attempt and the webhook is blocked.",
            NotificationEmailEventType = "Custom",
            NotificationEmailNotificationEmailTemplateID = template.NotificationEmailTemplateID,
            NotificationEmailSender = "no-reply",
            NotificationEmailSubject = NOTIFICATION_SUBJECT,
            NotificationEmailContent = NOTIFICATION_CONTENT,
        });
    }

    private void InstallScheduledTask()
    {
        if (taskProvider.Get().WhereEquals(nameof(ScheduledTaskConfigurationInfo.ScheduledTaskConfigurationName), TASK_NAME).Count > 0)
        {
            return;
        }

        var now = timeProvider.GetLocalNow().DateTime;
        taskProvider.Set(new ScheduledTaskConfigurationInfo
        {
            ScheduledTaskConfigurationGUID = taskGuid,
            ScheduledTaskConfigurationName = TASK_NAME,
            ScheduledTaskConfigurationDisplayName = "Webhooks (Labs) maintenance",
            ScheduledTaskConfigurationScheduledTaskIdentifier = WebhookMaintenanceScheduledTask.IDENTIFIER,
            ScheduledTaskConfigurationEnabled = true,
            ScheduledTaskConfigurationInterval = EveryMinutesInterval(now, TASK_INTERVAL_MINUTES),
            ScheduledTaskConfigurationNextRunTime = now.AddMinutes(TASK_INTERVAL_MINUTES),
            ScheduledTaskConfigurationData = string.Empty,
            ScheduledTaskConfigurationCreatedDynamically = false,
            ScheduledTaskConfigurationDeleteAfterLastRun = false,
        });
    }

    /// <summary>
    /// Interval string of the Scheduled tasks application: every <paramref name="minutes"/> minutes, all day, every day.
    /// </summary>
    internal static string EveryMinutesInterval(DateTime start, int minutes) =>
        string.Create(CultureInfo.InvariantCulture,
            $"minute;{start.ToString("M/d/yyyy h:mm:ss tt", CultureInfo.GetCultureInfo("en-US"))};{minutes};00:00:00;23:59:00;Sunday,Monday,Tuesday,Wednesday,Thursday,Friday,Saturday");
}
