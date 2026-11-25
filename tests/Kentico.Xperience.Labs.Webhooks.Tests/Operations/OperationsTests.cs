using System.Text;
using System.Text.Json;

using CMS.Base;
using CMS.EmailEngine;

using Kentico.Xperience.Labs.Webhooks.Admin;
using Kentico.Xperience.Labs.Webhooks.Admin.Data;
using Kentico.Xperience.Labs.Webhooks.Admin.Incoming.Pipeline;
using Kentico.Xperience.Labs.Webhooks.Admin.Logging;
using Kentico.Xperience.Labs.Webhooks.Admin.Operations;
using Kentico.Xperience.Labs.Webhooks.Admin.Outgoing.Delivery;
using Kentico.Xperience.Labs.Webhooks.Admin.Security;
using Kentico.Xperience.Labs.Webhooks.Admin.UIPages.CallLog;
using Kentico.Xperience.Labs.Webhooks.Admin.UIPages.Shared;

using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Labs.Webhooks.Tests.Operations;

public class WebhookMaintenanceSqlTests
{
    [Test]
    public void StalledDeliveries_RequeuesOnlyHeadsOfActiveWebhooksEnabledHere() => Assert.Multiple(() =>
    {
        string sql = WebhookMaintenanceSql.STALLED_DELIVERIES;
        Assert.That(sql, Does.Contain("[Position] = 1"));
        Assert.That(sql, Does.Contain("w.[OutgoingWebhookStatus] = 'Active'"));
        Assert.That(sql, Does.Contain("w.[OutgoingWebhookEnabledEnvironment] = @Environment"));
        // Per-source-object webhooks: one head per ordering key; deliveries without a key are independent
        Assert.That(sql, Does.Contain("WHEN w.[OutgoingWebhookOrderingMode] = 'PerSourceObject' THEN ISNULL(d.[DeliveryOrderingKey], CAST(d.[DeliveryID] AS nvarchar(20)))"));
        // Sending with an expired claim, or Pending and due for longer than the stall time
        Assert.That(sql, Does.Contain("[DeliveryStatus] = 'Sending' AND [DeliveryClaimedUntil] < @Now"));
        Assert.That(sql, Does.Contain("ISNULL([DeliveryNextAttemptWhen], [DeliveryCreatedWhen]) < @StalledBefore"));
    });

    [Test]
    public void PurgeDeliveries_KeepsTheDeliveryThatBlocksItsWebhook() => Assert.Multiple(() =>
    {
        string sql = WebhookMaintenanceSql.PURGE_DELIVERIES;
        Assert.That(sql, Does.Contain("'Succeeded', 'Skipped', 'Dropped'"));
        Assert.That(sql, Does.Contain("[OutgoingWebhookBlockedDeliveryID] = d.[DeliveryID]"));
        Assert.That(sql, Does.Not.Contain("'Pending'"));
    });

    [Test]
    public void PurgeQueueMessages_OnlyVisibleRowsOfFinishedOrMissingDeliveries() => Assert.Multiple(() =>
    {
        string sql = WebhookMaintenanceSql.PURGE_FINISHED_QUEUE_MESSAGES;
        Assert.That(sql, Does.Contain("[QueueMessageVisibleAfter] <= @Now"));
        Assert.That(sql, Does.Contain("TRY_CAST(q.[QueueMessageBody] AS int)"));
        Assert.That(sql, Does.Contain("NOT EXISTS"));
        Assert.That(sql, Does.Contain("'Pending', 'Sending'"));
    });

    [Test]
    public void PurgeStatements_DeleteInBatchesBeforeTheCutoff() => Assert.Multiple(() =>
    {
        string callLog = WebhookMaintenanceSql.PURGE_CALL_LOG;
        string history = WebhookMaintenanceSql.PURGE_CHANGE_HISTORY;
        Assert.That(callLog, Does.StartWith("DELETE TOP (@Batch)").And.Contain("[CallLogCreatedWhen] < @Cutoff"));
        Assert.That(history, Does.StartWith("DELETE TOP (@Batch)").And.Contain("[ChangeHistoryCreatedWhen] < @Cutoff"));
    });

    [Test]
    public void PurgeBlockedBacklog_DeletesOldPendingDeliveriesOfBlockedWebhooksOnly() => Assert.Multiple(() =>
    {
        string sql = WebhookMaintenanceSql.PURGE_BLOCKED_BACKLOG;
        Assert.That(sql, Does.StartWith("DELETE TOP (@Batch)"));
        Assert.That(sql, Does.Contain("w.[OutgoingWebhookStatus] = 'Blocked'"));
        Assert.That(sql, Does.Contain("d.[DeliveryStatus] = 'Pending'"));
        Assert.That(sql, Does.Contain("d.[DeliveryCreatedWhen] < @Cutoff"));
        Assert.That(sql, Does.Contain("d.[DeliveryID] <> ISNULL(w.[OutgoingWebhookBlockedDeliveryID], 0)"));
        Assert.That(sql, Does.Not.Contain("'Failed'").And.Not.Contain("'Sending'"));
    });

    [Test]
    public void Summary_ListsCountsAndErrors() =>
        Assert.That(
            new WebhookMaintenanceResult(2, 10, 1, 5, 4, 0, 3, 0, ["blobs: offline"]).Summary,
            Is.EqualTo("Requeued 2; purged call log 10, change history 1, deliveries 5, blocked webhooks' pending deliveries 4, queue rows 0, dead letters 3, blobs 0. Errors: blobs: offline"));
}

public class WebhooksOperationsInstallerTests
{
    [Test]
    public void EveryMinutesInterval_UsesTheSchedulerFormat() =>
        Assert.That(
            WebhooksOperationsInstaller.EveryMinutesInterval(new DateTime(2026, 11, 24, 16, 5, 9, DateTimeKind.Local), 5),
            Is.EqualTo("minute;11/24/2026 4:05:09 PM;5;00:00:00;23:59:00;Sunday,Monday,Tuesday,Wednesday,Thursday,Friday,Saturday"));

    [Test]
    public void NotificationContent_UsesEveryPlaceholder()
    {
        string[] placeholders = [.. typeof(WebhookBlockedNotificationPlaceholders).GetProperties()
            .Where(p => p.Name != nameof(WebhookBlockedNotificationPlaceholders.NotificationEmailName))
            .Select(p => "{{" + p.Name + "}}")];

        string template = WebhooksOperationsInstaller.NOTIFICATION_CONTENT + WebhooksOperationsInstaller.NOTIFICATION_SUBJECT;

        Assert.Multiple(() =>
        {
            foreach (string placeholder in placeholders)
            {
                Assert.That(template, Does.Contain(placeholder));
            }
            Assert.That(new WebhookBlockedNotificationPlaceholders().NotificationEmailName, Is.EqualTo("KenticoLabsWebhooks_WebhookBlocked"));
        });
    }
}

public class WebhookBlockedNotificationTests
{
    private static WebhookAdminLinks Links(string? serviceDomain, bool useSsl = true, TimeProvider? time = null, RecordingLogger? logger = null) =>
        new(
            new OptionsMonitorStub<SystemEmailOptions>(new SystemEmailOptions { ServiceDomain = serviceDomain }),
            new OptionsMonitorStub<UrlResolveOptions>(new UrlResolveOptions { UseSSL = useSsl }),
            time ?? TimeProvider.System,
            logger ?? new RecordingLogger());

    [Test]
    public void Placeholders_LinkToTheCallLogEntryUnderTheServiceDomain()
    {
        var links = Links("example.com");

        var placeholders = WebhookBlockedNotifier.CreatePlaceholders(new WebhookBlockedEvent(7, "CRM sync", "crm_sync", "", 42, "msg_1", "HTTP 500", 8, 1234), links);

        Assert.Multiple(() =>
        {
            Assert.That(placeholders.WebhookName, Is.EqualTo("CRM sync"));
            Assert.That(placeholders.WebhookCodeName, Is.EqualTo("crm_sync"));
            Assert.That(placeholders.FailedDeliveryId, Is.EqualTo("42"));
            Assert.That(placeholders.MessageId, Is.EqualTo("msg_1"));
            Assert.That(placeholders.LastError, Is.EqualTo("HTTP 500"));
            Assert.That(placeholders.AttemptCount, Is.EqualTo("8"));
            Assert.That(placeholders.CallLogUrl, Is.EqualTo("https://example.com/admin/webhooks/call-log/1234"));
            Assert.That(placeholders.WebhookUrl, Is.EqualTo("https://example.com/admin/webhooks/outgoing/7/general"));
        });
    }

    [Test]
    public void Placeholders_UseHttpWhenUrlResolveOptionsDisableSsl() =>
        Assert.That(
            WebhookBlockedNotifier.CreatePlaceholders(new WebhookBlockedEvent(7, "CRM sync", "crm_sync", "", 42, "msg_1", null, 2, 0), Links("localhost:44281", useSsl: false)).WebhookUrl,
            Is.EqualTo("http://localhost:44281/admin/webhooks/outgoing/7/general"));

    [Test]
    public void Placeholders_AreEmptyWithoutAServiceDomain_AndTheErrorIsLoggedOncePerHour()
    {
        var time = new ManualTimeProvider(new DateTimeOffset(2026, 11, 24, 10, 0, 0, TimeSpan.Zero));
        var logger = new RecordingLogger();
        var links = Links(null, time: time, logger: logger);
        var blocked = new WebhookBlockedEvent(7, "CRM sync", "crm_sync", "", 42, "msg_1", null, 2, 1234);

        var first = WebhookBlockedNotifier.CreatePlaceholders(blocked, links);
        time.Advance(TimeSpan.FromMinutes(59));
        WebhookBlockedNotifier.CreatePlaceholders(blocked, links);
        int afterSecond = logger.Errors.Count;
        time.Advance(TimeSpan.FromMinutes(2));
        WebhookBlockedNotifier.CreatePlaceholders(blocked, links);

        Assert.Multiple(() =>
        {
            Assert.That(first.WebhookUrl, Is.Empty);
            Assert.That(first.CallLogUrl, Is.Empty);
            Assert.That(first.LastError, Is.EqualTo("(none)"));
            Assert.That(first.WebhookName, Is.EqualTo("CRM sync"));
            Assert.That(afterSecond, Is.EqualTo(1));
            Assert.That(logger.Errors, Has.Count.EqualTo(2));
            Assert.That(logger.Errors[0], Does.Contain("ServiceDomain"));
        });
    }

    [TestCase("example.com", "https://example.com/admin")]
    [TestCase(" Example.com:8443 ", "https://example.com:8443/admin")]
    [TestCase("127.0.0.1:5000", "https://127.0.0.1:5000/admin")]
    [TestCase("[::1]:5000", "https://[::1]:5000/admin")]
    [TestCase("", null)]
    [TestCase("   ", null)]
    [TestCase("https://example.com", null)]
    [TestCase("example.com/admin", null)]
    [TestCase("user@example.com", null)]
    [TestCase("example.com?x=1", null)]
    [TestCase("example.com#x", null)]
    [TestCase("exa\"mple.com", null)]
    [TestCase("example.com:notaport", null)]
    public void AdministrationUrl_AcceptsOnlyAHostWithOptionalPort(string domain, string? expected) =>
        Assert.That(WebhookAdminLinks.BuildAdministrationUrl(domain, true), Is.EqualTo(expected));

    private sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset now = start;

        public override DateTimeOffset GetUtcNow() => now;

        public void Advance(TimeSpan by) => now += by;
    }
}

internal sealed class RecordingLogger : IWebhooksEventLogger
{
    public List<string> Errors { get; } = [];

    public List<string> Warnings { get; } = [];

    public List<string> Informations { get; } = [];

    public void LogError(string eventCode, string description) => Errors.Add(description);

    public void LogException(string eventCode, Exception exception, string? description = null) => Errors.Add(description ?? exception.Message);

    public void LogInformation(string eventCode, string description) => Informations.Add(description);

    public void LogWarning(string eventCode, string description) => Warnings.Add(description);
}

internal sealed class OptionsMonitorStub<T>(T value) : IOptionsMonitor<T>
{
    public T CurrentValue => value;

    public T Get(string? name) => value;

    public IDisposable? OnChange(Action<T, string?> listener) => null;
}

public class WebhookSignaturePreviewTests
{
    private const string URL = "https://example.com/webhooks/in/6f1c2a77-5b0e-4f2b-9a51-8f6f2e1d0a11";

    [Test]
    public void WithSecret_TheSignatureVerifies_AndTheSecretIsNotInTheResult()
    {
        string secret = StandardWebhooks.GenerateSecret();
        long timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        const string body = """{"name":"it's"}""";

        var preview = WebhookSignaturePreviewBuilder.Build(URL, WebhookAuthType.StandardWebhooks, "X-Api-Key", "msg_1", timestamp, body, secret);

        Assert.Multiple(() =>
        {
            Assert.That(preview.SignedContent, Is.EqualTo($"msg_1.{timestamp}.{body}"));
            Assert.That(
                StandardWebhooks.Verify("msg_1", timestamp.ToString(System.Globalization.CultureInfo.InvariantCulture), preview.Signature, Encoding.UTF8.GetBytes(body), [secret], DateTimeOffset.UtcNow),
                Is.EqualTo(StandardWebhooksVerificationResult.Valid));
            Assert.That(preview.Curl, Does.Contain($"-H 'webhook-signature: {preview.Signature}'"));
            Assert.That(preview.Curl, Does.Contain("--data-raw '{\"name\":\"it'\\''s\"}'"));
            Assert.That(preview.Curl + preview.SignedContent + preview.Note, Does.Not.Contain(secret));
            Assert.That(preview.Note, Is.Null);
        });
    }

    [Test]
    public void WithoutSecret_UsesAPlaceholder() => Assert.Multiple(() =>
    {
        var preview = WebhookSignaturePreviewBuilder.Build(URL, WebhookAuthType.StandardWebhooks, "X-Api-Key", "msg_1", 1700000000, "{}", null);
        Assert.That(preview.Signature, Is.Null);
        Assert.That(preview.Curl, Does.Contain("-H 'webhook-signature: <signature>'"));
        Assert.That(preview.Note, Does.Contain("signing secret"));
    });

    [Test]
    public void ApiKey_UsesTheHeaderWithAPlaceholder() => Assert.Multiple(() =>
    {
        var preview = WebhookSignaturePreviewBuilder.Build(URL, WebhookAuthType.ApiKey, "X-Partner-Key", "msg_1", 1700000000, "{}", "ignored");
        Assert.That(preview.Curl, Does.Contain("-H 'X-Partner-Key: <api-key>'"));
        Assert.That(preview.Curl, Does.Not.Contain("webhook-signature"));
        Assert.That(preview.Signature, Is.Null);
    });

    [TestCase("plain", "'plain'")]
    [TestCase("it's", "'it'\\''s'")]
    public void Quote_EscapesSingleQuotes(string value, string expected) =>
        Assert.That(WebhookSignaturePreviewBuilder.Quote(value), Is.EqualTo(expected));
}

public class WebhookSampleEventsTests
{
    [Test]
    public void EveryTypeHasSerializableData()
    {
        var now = DateTimeOffset.UtcNow;
        Assert.Multiple(() =>
        {
            Assert.That(WebhookSampleEvents.Types[0].Type, Is.EqualTo(WebhookSampleEvents.PING));
            Assert.That(WebhookSampleEvents.Types, Has.Count.EqualTo(12));
            foreach (var (type, _) in WebhookSampleEvents.Types)
            {
                var data = JsonSerializer.SerializeToElement(WebhookSampleEvents.Data(type, now), WebhookSettingsSerializerOptions.Web);
                Assert.That(data.ValueKind, Is.EqualTo(JsonValueKind.Object), type);
            }
        });
    }
}

public class WebhookDashboardBucketsTests
{
    [Test]
    public void MergeDeleted_CombinesDeletedWebhooksPerDirection()
    {
        var rows = WebhookDashboardBuckets.MergeDeleted(
        [
            new("Outgoing:1", "Inventory sync", "Outgoing", 2, 1, "2026-11-24 17:17", "/path"),
            new("Incoming:5", "Deleted webhook (5)", "Incoming", 4, 4, "2026-11-24 15:10", null),
            new("Incoming:6", "Deleted webhook (6)", "Incoming", 3, 1, "2026-11-24 16:00", null),
            new("Outgoing:7", "Deleted webhook (7)", "Outgoing", 6, 5, "2026-11-24 17:02", null),
        ]).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(rows, Has.Count.EqualTo(3));
            Assert.That(rows[0].Name, Is.EqualTo("Inventory sync"));
            var incoming = rows.Single(r => r.Key == "Incoming:deleted");
            Assert.That(incoming.Name, Is.EqualTo("Deleted webhooks (2)"));
            Assert.That(incoming.Calls, Is.EqualTo(7));
            Assert.That(incoming.Failures, Is.EqualTo(5));
            Assert.That(incoming.LastCall, Is.EqualTo("2026-11-24 16:00"));
            Assert.That(incoming.Path, Is.Null);
            Assert.That(rows.Single(r => r.Key == "Outgoing:deleted").Name, Is.EqualTo("Deleted webhook (7)"));
        });
    }

    [Test]
    public void Starts_Day_Is24HoursEndingWithTheCurrentHour()
    {
        var starts = WebhookDashboardBuckets.Starts(new DateTime(2026, 11, 24, 16, 35, 0, DateTimeKind.Local), WebhookDashboardRange.Day);
        Assert.Multiple(() =>
        {
            Assert.That(starts, Has.Count.EqualTo(24));
            Assert.That(starts[^1], Is.EqualTo(new DateTime(2026, 11, 24, 16, 0, 0, DateTimeKind.Local)));
            Assert.That(starts[0], Is.EqualTo(new DateTime(2026, 11, 23, 17, 0, 0, DateTimeKind.Local)));
        });
    }

    [Test]
    public void Starts_Week_Is7DaysEndingToday()
    {
        var starts = WebhookDashboardBuckets.Starts(new DateTime(2026, 11, 24, 16, 35, 0, DateTimeKind.Local), WebhookDashboardRange.Week);
        Assert.Multiple(() =>
        {
            Assert.That(starts, Has.Count.EqualTo(7));
            Assert.That(starts[^1], Is.EqualTo(new DateTime(2026, 11, 24, 0, 0, 0, DateTimeKind.Local)));
            Assert.That(starts[0], Is.EqualTo(new DateTime(2026, 11, 18, 0, 0, 0, DateTimeKind.Local)));
        });
    }

    [Test]
    public void Fill_GroupsStatusesAndIgnoresRowsOutsideTheBuckets()
    {
        var starts = WebhookDashboardBuckets.Starts(new DateTime(2026, 11, 24, 16, 0, 0, DateTimeKind.Local), WebhookDashboardRange.Week);
        var series = WebhookDashboardBuckets.Fill(starts, WebhookDashboardRange.Week,
        [
            (new DateTime(2026, 11, 24, 0, 0, 0, DateTimeKind.Local), "Succeeded", 5),
            (new DateTime(2026, 11, 24, 0, 0, 0, DateTimeKind.Local), "Failed", 2),
            (new DateTime(2026, 11, 24, 0, 0, 0, DateTimeKind.Local), "Rejected", 1),
            (new DateTime(2026, 11, 23, 0, 0, 0, DateTimeKind.Local), "Duplicate", 3),
            (new DateTime(2026, 11, 23, 0, 0, 0, DateTimeKind.Local), "RateLimited", 4),
            (new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Local), "Succeeded", 99),
        ]);

        Assert.Multiple(() =>
        {
            Assert.That(series.Labels[^1], Is.EqualTo("Nov 24"));
            Assert.That(series.Succeeded.Sum(), Is.EqualTo(5));
            Assert.That(series.Failed[^1], Is.EqualTo(3));
            Assert.That(series.Other[^2], Is.EqualTo(7));
        });
    }

    [TestCase("Outgoing:5", WebhookCallDirection.Outgoing, 5)]
    [TestCase("Incoming:12", WebhookCallDirection.Incoming, 12)]
    public void ParseKey_ReadsDirectionAndId(string key, WebhookCallDirection direction, int id) =>
        Assert.That(WebhookDashboardBuckets.ParseKey(key), Is.EqualTo((direction, id)));

    [TestCase(null)]
    [TestCase("")]
    [TestCase("all")]
    [TestCase("Sideways:1")]
    [TestCase("Outgoing:-1")]
    public void ParseKey_InvalidIsNull(string? key) => Assert.That(WebhookDashboardBuckets.ParseKey(key), Is.Null);
}

public class WebhookListingStatusTests
{
    [Test]
    public void OutgoingStatus() => Assert.Multiple(() =>
    {
        Assert.That(WebhookListingCells.OutgoingStatus("Active", false, "", "Production", 0).Label, Is.EqualTo("Disabled"));
        Assert.That(WebhookListingCells.OutgoingStatus("Active", true, "QA", "Production", 0).Label, Is.EqualTo("Disabled here"));
        Assert.That(WebhookListingCells.OutgoingStatus("Active", true, "", "Production", 0).TooltipText, Does.Contain("another environment"));
        Assert.That(WebhookListingCells.OutgoingStatus("Blocked", true, "Production", "Production", 3).Label, Is.EqualTo("Blocked"));
        Assert.That(WebhookListingCells.OutgoingStatus("Active", true, "Production", "Production", 0).Label, Is.EqualTo("Active"));
        Assert.That(WebhookListingCells.OutgoingStatus("Active", true, "Production", "Production", 2).TooltipText, Does.Contain("2 failed attempts"));
    });

    [Test]
    public void IncomingStatus() => Assert.Multiple(() =>
    {
        Assert.That(WebhookListingCells.IncomingStatus(true, "Production", "Production").Label, Is.EqualTo("Enabled"));
        Assert.That(WebhookListingCells.IncomingStatus(true, "Development", "Production").Label, Is.EqualTo("Disabled here"));
        Assert.That(WebhookListingCells.IncomingStatus(false, "", "Production").Label, Is.EqualTo("Disabled"));
    });

    [Test]
    public void IsDisabledHere() => Assert.Multiple(() =>
    {
        Assert.That(WebhookListingCells.IsDisabledHere(true, "QA", "Production"), Is.True);
        Assert.That(WebhookListingCells.IsDisabledHere(true, null, "Production"), Is.True);
        Assert.That(WebhookListingCells.IsDisabledHere(true, "production", "Production"), Is.False);
        Assert.That(WebhookListingCells.IsDisabledHere(false, "QA", "Production"), Is.False);
    });

    [TestCase("", "—")]
    [TestCase("[\"page.published\"]", "page.published")]
    [TestCase("[\"a\",\"b\"]", "a +1 more")]
    [TestCase("[\"a\",\"b\",\"c\",\"d\"]", "a +3 more")]
    public void EventTypesShort(string json, string expected) =>
        Assert.That(WebhookListingCells.EventTypesShort(json), Is.EqualTo(expected));
}

public class CallLogDetailMapperTests
{
    [Test]
    public void ParseHeaders_SortsByName_AndKeepsRedactedValues()
    {
        var headers = CallLogDetailMapper.ParseHeaders("""{"webhook-signature":"[redacted]","Authorization":"[redacted]","Content-Type":"application/json"}""");
        Assert.That(headers.Select(h => $"{h.Name}={h.Value}"), Is.EqualTo(new[]
        {
            "Authorization=[redacted]",
            "Content-Type=application/json",
            "webhook-signature=[redacted]",
        }));
    }

    [Test]
    public void ParseHeaders_EmptyOrInvalid() => Assert.Multiple(() =>
    {
        Assert.That(CallLogDetailMapper.ParseHeaders(null), Is.Empty);
        Assert.That(CallLogDetailMapper.ParseHeaders("not json"), Has.Count.EqualTo(1));
    });

    [Test]
    public void PrettyJson_IndentsJson_AndKeepsOtherText() => Assert.Multiple(() =>
    {
        Assert.That(CallLogDetailMapper.PrettyJson("{\"a\":1}"), Is.EqualTo("{\n  \"a\": 1\n}").Or.EqualTo("{\r\n  \"a\": 1\r\n}"));
        Assert.That(CallLogDetailMapper.PrettyJson("plain <b>text</b>"), Is.EqualTo("plain <b>text</b>"));
        Assert.That(CallLogDetailMapper.PrettyJson(" "), Is.Null);
    });

    [Test]
    public void ToDelivery_BlockingFailedDelivery_CanBeReplayedAndSkipped()
    {
        var delivery = CallLogDetailMapper.ToDelivery(State(WebhookDeliveryStatus.Failed, OutgoingWebhookState.Blocked, blockedDeliveryId: 10));
        Assert.Multiple(() =>
        {
            Assert.That(delivery.BlocksWebhook, Is.True);
            Assert.That(delivery.CanReplay, Is.True);
            Assert.That(delivery.CanSkip, Is.True);
        });
    }

    [Test]
    public void ToDelivery_SucceededCanBeReplayedNotSkipped_SendingNeither() => Assert.Multiple(() =>
    {
        var succeeded = CallLogDetailMapper.ToDelivery(State(WebhookDeliveryStatus.Succeeded, OutgoingWebhookState.Active, 0));
        Assert.That((succeeded.BlocksWebhook, succeeded.CanReplay, succeeded.CanSkip), Is.EqualTo((false, true, false)));
        var sending = CallLogDetailMapper.ToDelivery(State(WebhookDeliveryStatus.Sending, OutgoingWebhookState.Active, 0));
        Assert.That((sending.CanReplay, sending.CanSkip), Is.EqualTo((false, false)));
    });

    [Test]
    public void IsDeadLetteredIncoming() => Assert.Multiple(() =>
    {
        Assert.That(CallLogDetailMapper.IsDeadLetteredIncoming("Incoming", "Failed", "Timeout. Gave up after 5 attempts; the call was moved to the dead-letter queue."), Is.True);
        Assert.That(CallLogDetailMapper.IsDeadLetteredIncoming("Incoming", "Failed", "Timeout."), Is.False);
        Assert.That(CallLogDetailMapper.IsDeadLetteredIncoming("Outgoing", "Failed", "moved to the dead-letter queue"), Is.False);
    });

    [TestCase("1h", 1)]
    [TestCase("24h", 24)]
    [TestCase("7d", 168)]
    public void Period(string value, int hours) =>
        Assert.That(CallLogPeriodWhereConditionBuilder.Period(value), Is.EqualTo(TimeSpan.FromHours(hours)));

    [Test]
    public void Period_UnknownIsNull() => Assert.That(CallLogPeriodWhereConditionBuilder.Period("forever"), Is.Null);

    private static DeliveryState State(WebhookDeliveryStatus status, OutgoingWebhookState webhookState, int blockedDeliveryId) =>
        new(10, 1, "msg_1", "{}", 3, null, status, 2, null, null, true, true, "Production", webhookState, blockedDeliveryId, WebhookOrderingMode.StrictPerWebhook);
}

public class WebhookDeadLetterServiceTests
{
    private static IncomingQueueMessage Message(Guid webhook, string messageId) => new()
    {
        WebhookId = 1,
        WebhookGuid = webhook,
        MessageId = messageId,
        Timestamp = DateTimeOffset.UtcNow,
        ReceivedWhen = DateTimeOffset.UtcNow,
    };

    [Test]
    public void Matches_FiltersByWebhookAndMessage()
    {
        var webhook = Guid.NewGuid();
        var message = Message(webhook, "msg_1");
        Assert.Multiple(() =>
        {
            Assert.That(WebhookDeadLetterService.Matches(message, null, null), Is.True);
            Assert.That(WebhookDeadLetterService.Matches(message, webhook, null), Is.True);
            Assert.That(WebhookDeadLetterService.Matches(message, webhook, "msg_1"), Is.True);
            Assert.That(WebhookDeadLetterService.Matches(message, webhook, "msg_2"), Is.False);
            Assert.That(WebhookDeadLetterService.Matches(message, Guid.NewGuid(), null), Is.False);
        });
    }
}

internal sealed class StaticOptionsMonitor(KenticoLabsWebhooksOptions value) : IOptionsMonitor<KenticoLabsWebhooksOptions>
{
    public KenticoLabsWebhooksOptions CurrentValue => value;

    public KenticoLabsWebhooksOptions Get(string? name) => value;

    public IDisposable? OnChange(Action<KenticoLabsWebhooksOptions, string?> listener) => null;
}
