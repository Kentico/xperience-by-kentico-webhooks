using System.Text.Json;

using Kentico.Xperience.Labs.Webhooks.Admin.Data;
using Kentico.Xperience.Labs.Webhooks.Admin.Outgoing;
using Kentico.Xperience.Labs.Webhooks.Admin.Outgoing.Delivery;
using Kentico.Xperience.Labs.Webhooks.Admin.Outgoing.Events;

namespace Kentico.Xperience.Labs.Webhooks.Tests.Outgoing;

public class OutgoingSubscriptionMatcherTests
{
    private static OutgoingSubscription Subscription(
        string[] events,
        string[]? contentTypes = null,
        string[]? channels = null,
        string[]? workspaces = null,
        string[]? objectTypes = null,
        string[]? forms = null) =>
        new(
            1,
            Guid.NewGuid(),
            "hook",
            OutgoingSubscription.Set(events),
            OutgoingSubscription.Set(contentTypes ?? []),
            OutgoingSubscription.Set(channels ?? []),
            OutgoingSubscription.Set(workspaces ?? []),
            OutgoingSubscription.Set(objectTypes ?? ["om.contact"]),
            OutgoingSubscription.Set(forms ?? []),
            WebhookOrderingMode.StrictPerWebhook);

    [Test]
    public void Event_Type_Must_Be_Subscribed()
    {
        var subscription = Subscription([WebhookEventTypes.PAGE_PUBLISHED]);

        Assert.Multiple(() =>
        {
            Assert.That(OutgoingSubscriptionMatcher.Matches(subscription, new(WebhookEventTypes.PAGE_PUBLISHED, "A.B", "site")), Is.True);
            Assert.That(OutgoingSubscriptionMatcher.Matches(subscription, new(WebhookEventTypes.PAGE_DELETED, "A.B", "site")), Is.False);
        });
    }

    [Test]
    public void Empty_Filters_Match_Everything()
    {
        var subscription = Subscription([WebhookEventTypes.CONTENT_PUBLISHED, WebhookEventTypes.FORM_SUBMITTED]);

        Assert.Multiple(() =>
        {
            Assert.That(OutgoingSubscriptionMatcher.Matches(subscription, new(WebhookEventTypes.CONTENT_PUBLISHED, "A.B", WorkspaceName: null)), Is.True);
            Assert.That(OutgoingSubscriptionMatcher.Matches(subscription, new(WebhookEventTypes.FORM_SUBMITTED, FormName: "Contact")), Is.True);
        });
    }

    [Test]
    public void Content_Type_And_Channel_Filters_Apply_To_Pages()
    {
        var subscription = Subscription([WebhookEventTypes.PAGE_PUBLISHED], contentTypes: ["DancingGoat.ArticlePage"], channels: ["DancingGoatPages"]);

        Assert.Multiple(() =>
        {
            Assert.That(OutgoingSubscriptionMatcher.Matches(subscription, new(WebhookEventTypes.PAGE_PUBLISHED, "dancinggoat.articlepage", "DancingGoatPages")), Is.True);
            Assert.That(OutgoingSubscriptionMatcher.Matches(subscription, new(WebhookEventTypes.PAGE_PUBLISHED, "DancingGoat.HomePage", "DancingGoatPages")), Is.False);
            Assert.That(OutgoingSubscriptionMatcher.Matches(subscription, new(WebhookEventTypes.PAGE_PUBLISHED, "DancingGoat.ArticlePage", "Other")), Is.False);
        });
    }

    [Test]
    public void Workspace_Filter_Applies_To_Content_Items_Not_Pages()
    {
        var subscription = Subscription([WebhookEventTypes.CONTENT_PUBLISHED, WebhookEventTypes.PAGE_PUBLISHED], workspaces: ["Marketing"]);

        Assert.Multiple(() =>
        {
            Assert.That(OutgoingSubscriptionMatcher.Matches(subscription, new(WebhookEventTypes.CONTENT_PUBLISHED, "A.B", WorkspaceName: "Marketing")), Is.True);
            Assert.That(OutgoingSubscriptionMatcher.Matches(subscription, new(WebhookEventTypes.CONTENT_PUBLISHED, "A.B", WorkspaceName: "Other")), Is.False);
            Assert.That(OutgoingSubscriptionMatcher.Matches(subscription, new(WebhookEventTypes.CONTENT_PUBLISHED, "A.B", WorkspaceName: null)), Is.False);
            Assert.That(OutgoingSubscriptionMatcher.Matches(subscription, new(WebhookEventTypes.PAGE_PUBLISHED, "A.B", "site")), Is.True);
        });
    }

    [Test]
    public void Object_Events_Need_A_Subscribed_Object_Type()
    {
        var subscription = Subscription([WebhookEventTypes.OBJECT_CREATED], objectTypes: ["om.contact"]);

        Assert.Multiple(() =>
        {
            Assert.That(OutgoingSubscriptionMatcher.Matches(subscription, new(WebhookEventTypes.OBJECT_CREATED, ObjectType: "OM.Contact")), Is.True);
            Assert.That(OutgoingSubscriptionMatcher.Matches(subscription, new(WebhookEventTypes.OBJECT_CREATED, ObjectType: "cms.eventlog")), Is.False);
            Assert.That(OutgoingSubscriptionMatcher.Matches(subscription, new(WebhookEventTypes.OBJECT_CREATED)), Is.False);
        });
    }

    [Test]
    public void Form_Channel_Filter_Does_Not_Match_Unknown_Channel()
    {
        var subscription = Subscription([WebhookEventTypes.FORM_SUBMITTED], channels: ["DancingGoatPages"], forms: ["Contact"]);

        Assert.Multiple(() =>
        {
            Assert.That(OutgoingSubscriptionMatcher.Matches(subscription, new(WebhookEventTypes.FORM_SUBMITTED, ChannelName: "DancingGoatPages", FormName: "Contact")), Is.True);
            Assert.That(OutgoingSubscriptionMatcher.Matches(subscription, new(WebhookEventTypes.FORM_SUBMITTED, FormName: "Contact")), Is.False);
            Assert.That(OutgoingSubscriptionMatcher.Matches(subscription, new(WebhookEventTypes.FORM_SUBMITTED, ChannelName: "DancingGoatPages", FormName: "Other")), Is.False);
        });
    }

    [Test]
    public void Workflow_Events_Use_Channel_For_Pages_And_Workspace_For_Content_Items()
    {
        var subscription = Subscription([WebhookEventTypes.WORKFLOW_STEP_CHANGED], channels: ["site"], workspaces: ["Marketing"]);

        Assert.Multiple(() =>
        {
            Assert.That(OutgoingSubscriptionMatcher.Matches(subscription, new(WebhookEventTypes.WORKFLOW_STEP_CHANGED, "A.B", ChannelName: "site")), Is.True);
            Assert.That(OutgoingSubscriptionMatcher.Matches(subscription, new(WebhookEventTypes.WORKFLOW_STEP_CHANGED, "A.B", WorkspaceName: "Marketing")), Is.True);
            Assert.That(OutgoingSubscriptionMatcher.Matches(subscription, new(WebhookEventTypes.WORKFLOW_STEP_CHANGED, "A.B", WorkspaceName: "Other")), Is.False);
        });
    }

    [Test]
    public void Custom_Events_Have_No_Filters()
    {
        var subscription = Subscription(["custom.order-shipped"], contentTypes: ["A.B"], channels: ["site"]);

        Assert.That(OutgoingSubscriptionMatcher.Matches(subscription, new("custom.order-shipped")), Is.True);
    }

    [Test]
    public void Set_Indexes_By_Event_Type()
    {
        var pages = Subscription([WebhookEventTypes.PAGE_PUBLISHED]);
        var custom = Subscription(["custom.a"]);
        var set = new OutgoingSubscriptionSet([pages, custom]);

        Assert.Multiple(() =>
        {
            Assert.That(set.HasSubscribers(WebhookEventTypes.PAGE_PUBLISHED), Is.True);
            Assert.That(set.HasSubscribers(WebhookEventTypes.PAGE_DELETED), Is.False);
            Assert.That(set.Match(new("custom.a")), Is.EquivalentTo(new[] { custom }));
            Assert.That(OutgoingSubscriptionSet.Empty.HasSubscribers("custom.a"), Is.False);
        });
    }
}

public class WebhookBackoffTests
{
    private static readonly TimeSpan baseDelay = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan maxDelay = TimeSpan.FromMinutes(1);

    [TestCase(1, 5)]
    [TestCase(2, 10)]
    [TestCase(3, 20)]
    [TestCase(4, 40)]
    [TestCase(5, 60)]
    [TestCase(30, 60)]
    public void Doubles_Up_To_The_Maximum_Without_Jitter(int attempt, int expectedSeconds) =>
        Assert.That(WebhookBackoff.GetDelay(attempt, baseDelay, maxDelay, 0.5), Is.EqualTo(TimeSpan.FromSeconds(expectedSeconds)));

    [Test]
    public void Jitter_Stays_Within_Twenty_Percent_And_Below_Maximum() => Assert.Multiple(() =>
                                                                               {
                                                                                   Assert.That(WebhookBackoff.GetDelay(2, baseDelay, maxDelay, 0), Is.EqualTo(TimeSpan.FromSeconds(8)));
                                                                                   Assert.That(WebhookBackoff.GetDelay(2, baseDelay, maxDelay, 1), Is.EqualTo(TimeSpan.FromSeconds(12)));
                                                                                   Assert.That(WebhookBackoff.GetDelay(10, baseDelay, maxDelay, 1), Is.EqualTo(maxDelay));
                                                                               });
}

public class WebhookDeliveryPlannerTests
{
    private static PendingDelivery Pending(int webhookId, string id, DateTimeOffset at) =>
        new(webhookId, new WebhookEnvelope
        {
            Id = id,
            Type = "custom.a",
            Timestamp = at,
            Data = JsonDocument.Parse("{}").RootElement,
            OrderingKey = "key",
        }, at);

    [Test]
    public void Groups_Per_Webhook_In_Buffer_Order_And_Skips_Dropped()
    {
        var now = DateTimeOffset.UtcNow;
        var items = new[] { Pending(1, "a", now), Pending(2, "b", now), Pending(1, "c", now), Pending(3, "d", now) };

        var plan = WebhookDeliveryPlanner.Plan(items, i => i.WebhookId == 3);

        Assert.Multiple(() =>
        {
            Assert.That(plan.Select(p => p.WebhookId), Is.EqualTo(new[] { 1, 2 }));
            Assert.That(plan[0].Deliveries.Select(d => d.Envelope.Id), Is.EqualTo(new[] { "a", "c" }));
        });
    }

    [Test]
    public void Stored_Envelope_Carries_Sequence_Number()
    {
        var row = WebhookDeliveryPlanner.ToNewDelivery(Pending(4, "msg_1", DateTimeOffset.UtcNow), 17);
        var envelope = WebhookEnvelope.FromStorageJson(row.EnvelopeJson);

        Assert.Multiple(() =>
        {
            Assert.That(row.SequenceNumber, Is.EqualTo(17));
            Assert.That(row.MessageId, Is.EqualTo("msg_1"));
            Assert.That(row.OrderingKey, Is.EqualTo("key"));
            Assert.That(envelope.SequenceNumber, Is.EqualTo(17));
        });
    }

    [Test]
    public void Drop_List_Drops_Only_Deliveries_Buffered_Before_The_Signal()
    {
        var time = new ManualTimeProvider(new DateTimeOffset(2026, 11, 24, 10, 0, 0, TimeSpan.Zero));
        var dropList = new WebhookDropList(time);
        var before = Pending(1, "a", time.GetUtcNow());
        time.Advance(TimeSpan.FromSeconds(1));
        dropList.Drop(1);
        time.Advance(TimeSpan.FromSeconds(1));
        var after = Pending(1, "b", time.GetUtcNow());

        Assert.Multiple(() =>
        {
            Assert.That(dropList.IsDropped(before), Is.True);
            Assert.That(dropList.IsDropped(after), Is.False);
            Assert.That(dropList.IsDropped(Pending(2, "c", before.BufferedAt)), Is.False);
        });
    }

    private sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset now = start;

        public override DateTimeOffset GetUtcNow() => now;

        public void Advance(TimeSpan by) => now += by;
    }
}

public class WebhookDeliverySqlTests
{
    [Test]
    public void Strict_Claim_Waits_For_Older_Unfinished_Deliveries_Of_The_Webhook()
    {
        string sql = WebhookDeliveryStore.BuildClaimSql(WebhookOrderingMode.StrictPerWebhook);

        Assert.Multiple(() =>
        {
            Assert.That(sql, Does.Contain("o.[DeliverySequenceNumber] < d.[DeliverySequenceNumber]"));
            Assert.That(sql, Does.Contain("o.[DeliveryStatus] IN ('Pending', 'Sending', 'Failed')"));
            Assert.That(sql, Does.Contain("[OutgoingWebhookStatus] = 'Active'"));
            Assert.That(sql, Does.Not.Contain("DeliveryOrderingKey] = d.[DeliveryOrderingKey]"));
        });
    }

    [Test]
    public void Per_Source_Object_Claim_Compares_Ordering_Keys()
    {
        string sql = WebhookDeliveryStore.BuildClaimSql(WebhookOrderingMode.PerSourceObject);

        Assert.That(sql, Does.Contain("o.[DeliveryOrderingKey] = d.[DeliveryOrderingKey]"));
    }

    [Test]
    public void Batch_Message_Id_Is_Stable_For_The_Same_Batch()
    {
        var a = Envelope("msg_a");
        var b = Envelope("msg_b");

        Assert.Multiple(() =>
        {
            Assert.That(WebhookRequestSender.BatchMessageId([a]), Is.EqualTo("msg_a"));
            Assert.That(WebhookRequestSender.BatchMessageId([a, b]), Is.EqualTo("msg_a_batch2"));
        });
    }

    private static WebhookEnvelope Envelope(string id) => new()
    {
        Id = id,
        Type = "custom.a",
        Timestamp = DateTimeOffset.UnixEpoch,
        Data = JsonDocument.Parse("{}").RootElement,
    };
}

public class ObjectEventPayloadTests
{
    [TestCase("ContactEmail", true)]
    [TestCase("UserPassword", false)]
    [TestCase("ContactSalt", false)]
    [TestCase("ApiKeyHash", false)]
    [TestCase("AccessToken", false)]
    [TestCase("Sensitive", false)]
    public void Leaves_Out_Secret_Looking_And_Sensitive_Columns(string column, bool allowed) =>
        Assert.That(ObjectEventPayload.IsAllowedField(column, "x", new HashSet<string>(["Sensitive"], StringComparer.OrdinalIgnoreCase)), Is.EqualTo(allowed));

    [Test]
    public void Leaves_Out_Binary_Values() =>
        Assert.That(ObjectEventPayload.IsAllowedField("ContactPhoto", new byte[] { 1 }, new HashSet<string>()), Is.False);
}

public class WebhookEventDispatcherTests
{
    [Test]
    public void Buffers_One_Delivery_Per_Matching_Webhook_With_Own_Message_Ids()
    {
        var a = new OutgoingSubscription(1, Guid.NewGuid(), "a", OutgoingSubscription.Set(["custom.x"]), Empty(), Empty(), Empty(), Empty(), Empty(), WebhookOrderingMode.StrictPerWebhook);
        var b = a with { WebhookId = 2, CodeName = "b" };
        var buffer = new ListBuffer();
        var dispatcher = new WebhookEventDispatcher(new FixedCache(new([a, b])), buffer, TimeProvider.System, new NullLogger());
        int calls = 0;

        int count = dispatcher.Raise(new("custom.x"), () => { calls++; return new { orderId = 5 }; }, null, "order-5");
        int none = dispatcher.Raise(new("custom.other"), () => { calls++; return new { }; }, null, null);

        Assert.Multiple(() =>
        {
            Assert.That(count, Is.EqualTo(2));
            Assert.That(none, Is.Zero);
            Assert.That(calls, Is.EqualTo(1), "Data is built once, and only when a webhook matches.");
            Assert.That(buffer.Items.Select(i => i.WebhookId), Is.EqualTo(new[] { 1, 2 }));
            Assert.That(buffer.Items[0].Envelope.Id, Is.Not.EqualTo(buffer.Items[1].Envelope.Id));
            Assert.That(buffer.Items[0].Envelope.Data.GetProperty("orderId").GetInt32(), Is.EqualTo(5));
            Assert.That(buffer.Items[0].Envelope.OrderingKey, Is.EqualTo("order-5"));
        });
    }

    [Test]
    public async Task Publisher_Normalizes_And_Validates_Custom_Names()
    {
        var subscription = new OutgoingSubscription(1, Guid.NewGuid(), "a", OutgoingSubscription.Set(["custom.order-shipped"]), Empty(), Empty(), Empty(), Empty(), Empty(), WebhookOrderingMode.StrictPerWebhook);
        var buffer = new ListBuffer();
        var publisher = new WebhookEventPublisher(new WebhookEventDispatcher(new FixedCache(new([subscription])), buffer, TimeProvider.System, new NullLogger()));

        await publisher.PublishAsync("custom.Order-Shipped", new { id = 1 });

        Assert.Multiple(() =>
        {
            Assert.That(buffer.Items, Has.Count.EqualTo(1));
            Assert.That(buffer.Items[0].Envelope.Type, Is.EqualTo("custom.order-shipped"));
            Assert.That(() => publisher.PublishAsync("bad name!", new { }), Throws.ArgumentException);
        });
    }

    private static IReadOnlySet<string> Empty() => OutgoingSubscription.Set([]);

    private sealed class FixedCache(OutgoingSubscriptionSet set) : IOutgoingSubscriptionCache
    {
        public OutgoingSubscriptionSet Get() => set;
    }

    private sealed class ListBuffer : IWebhookDeliveryBuffer
    {
        public List<PendingDelivery> Items { get; } = [];

        public void Add(PendingDelivery delivery) => Items.Add(delivery);

        public void Drop(int webhookId)
        {
        }

        public void FlushNow()
        {
        }

        public void SetFlushInterval(TimeSpan interval)
        {
        }
    }

    private sealed class NullLogger : Admin.Logging.IWebhooksEventLogger
    {
        public void LogError(string eventCode, string description)
        {
        }

        public void LogException(string eventCode, Exception exception, string? description = null) => throw exception;

        public void LogInformation(string eventCode, string description)
        {
        }

        public void LogWarning(string eventCode, string description)
        {
        }
    }
}
