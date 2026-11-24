using System.Text;
using System.Text.Json;

using Kentico.Xperience.Labs.Webhooks.Admin.Components;
using Kentico.Xperience.Labs.Webhooks.Admin.Data;
using Kentico.Xperience.Labs.Webhooks.Admin.Incoming;
using Kentico.Xperience.Labs.Webhooks.Admin.Outgoing;

namespace Kentico.Xperience.Labs.Webhooks.Tests.Contracts;

public class ContractTests
{
    private static readonly WebhookReference webhook = new(5, Guid.Parse("11111111-2222-3333-4444-555555555555"), "orders", "Orders");

    [Test]
    public void Envelope_Payload_Is_Standard_Webhooks_Shape()
    {
        var envelope = CreateEnvelope();

        string json = Encoding.UTF8.GetString(envelope.ToPayloadJson());

        Assert.That(json, Is.EqualTo("""{"type":"custom.order-shipped","timestamp":"2026-11-24T10:00:00.000Z","data":{"orderId":42}}"""));
    }

    [Test]
    public void Envelope_Storage_Json_Round_Trips_Metadata()
    {
        var envelope = CreateEnvelope();

        var copy = WebhookEnvelope.FromStorageJson(envelope.ToStorageJson());

        Assert.Multiple(() =>
        {
            Assert.That(copy.Id, Is.EqualTo(envelope.Id));
            Assert.That(copy.Type, Is.EqualTo(envelope.Type));
            Assert.That(copy.Timestamp, Is.EqualTo(envelope.Timestamp));
            Assert.That(copy.Data.GetRawText(), Is.EqualTo(envelope.Data.GetRawText()));
            Assert.That(copy.Source, Is.EqualTo(envelope.Source));
            Assert.That(copy.SequenceNumber, Is.EqualTo(7));
            Assert.That(copy.OrderingKey, Is.EqualTo("order-42"));
        });
    }

    [Test]
    public void New_Message_Ids_Are_Prefixed_And_Unique()
    {
        string a = WebhookEnvelope.NewMessageId();
        string b = WebhookEnvelope.NewMessageId();

        Assert.Multiple(() =>
        {
            Assert.That(a, Does.Match("^msg_[0-9a-f]{32}$"));
            Assert.That(b, Is.Not.EqualTo(a));
        });
    }

    [Test]
    public async Task Passthrough_Sends_Payload_To_Target_Url()
    {
        var target = new Uri("https://hooks.example.com/in");
        var context = new OutgoingWebhookContext(webhook, target, CreateEnvelope(), null);

        var request = await new PassthroughWebhookTransformer().TransformAsync(context, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(request.Url, Is.EqualTo(target));
            Assert.That(request.Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(request.ContentType, Is.EqualTo("application/json"));
            Assert.That(request.Body.ToArray(), Is.EqualTo(context.Envelope.ToPayloadJson()));
            Assert.That(new PassthroughWebhookTransformer().SupportsBatching, Is.True);
        });
    }

    [Test]
    public void Batch_Not_Supported_By_Default()
    {
        IOutgoingWebhookTransformer transformer = new SingleOnlyTransformer();
        var context = new OutgoingWebhookBatchContext(webhook, new Uri("https://x.example.com"), [CreateEnvelope()], null);

        Assert.Multiple(() =>
        {
            Assert.That(transformer.SupportsBatching, Is.False);
            Assert.That(() => transformer.TransformBatchAsync(context, CancellationToken.None), Throws.TypeOf<NotSupportedException>());
        });
    }

    [Test]
    public async Task Passthrough_Batch_Is_Json_Array_Of_Payloads_With_Ids()
    {
        IOutgoingWebhookTransformer transformer = new PassthroughWebhookTransformer();
        var second = CreateEnvelope();
        second = new WebhookEnvelope { Id = "msg_def", Type = second.Type, Timestamp = second.Timestamp, Data = second.Data };
        var context = new OutgoingWebhookBatchContext(webhook, new Uri("https://x.example.com"), [CreateEnvelope(), second], null);

        var request = await transformer.TransformBatchAsync(context, CancellationToken.None);

        Assert.That(
            Encoding.UTF8.GetString(request.Body.Span),
            Is.EqualTo("""[{"id":"msg_abc","type":"custom.order-shipped","timestamp":"2026-11-24T10:00:00.000Z","data":{"orderId":42}},{"id":"msg_def","type":"custom.order-shipped","timestamp":"2026-11-24T10:00:00.000Z","data":{"orderId":42}}]"""));
    }

    [Test]
    public void Incoming_Context_Reads_Body_And_Headers()
    {
        var context = new IncomingWebhookContext(
            webhook,
            "msg_1",
            DateTimeOffset.UnixEpoch,
            new Dictionary<string, string> { ["Content-Type"] = "application/json" },
            """{"email":"a@example.com"}"""u8.ToArray(),
            "application/json",
            null);

        Assert.Multiple(() =>
        {
            Assert.That(context.Headers["content-type"], Is.EqualTo("application/json"));
            Assert.That(context.BodyAsString(), Is.EqualTo("""{"email":"a@example.com"}"""));
            Assert.That(context.BodyAsJson().GetProperty("email").GetString(), Is.EqualTo("a@example.com"));
            Assert.That(context.DeserializeBody<EmailBody>()!.Email, Is.EqualTo("a@example.com"));
        });
    }

    [Test]
    public void Incoming_Results_Validate_Status_Codes() => Assert.Multiple(() =>
                                                                 {
                                                                     Assert.That(IncomingWebhookResult.Success().StatusCode, Is.EqualTo(200));
                                                                     Assert.That(IncomingWebhookResult.Rejected(422, "bad").Kind, Is.EqualTo(IncomingWebhookResultKind.Rejected));
                                                                     Assert.That(IncomingWebhookResult.RetryLater("busy", TimeSpan.FromSeconds(5)).StatusCode, Is.EqualTo(503));
                                                                     Assert.That(() => IncomingWebhookResult.Success(500), Throws.TypeOf<ArgumentOutOfRangeException>());
                                                                     Assert.That(() => IncomingWebhookResult.Rejected(500, "bad"), Throws.TypeOf<ArgumentOutOfRangeException>());
                                                                     Assert.That(() => IncomingWebhookResult.Rejected(400, " "), Throws.ArgumentException);
                                                                     Assert.That(() => IncomingWebhookResult.RetryLater("busy", TimeSpan.FromSeconds(-1)), Throws.TypeOf<ArgumentOutOfRangeException>());
                                                                 });

    [Test]
    public void Log_Processor_Summary_Is_Truncated()
    {
        var context = new IncomingWebhookContext(webhook, "msg_1", DateTimeOffset.UnixEpoch, new Dictionary<string, string>(), Encoding.UTF8.GetBytes(new string('x', 2000)), "text/plain", null);

        string summary = LogWebhookProcessor.BuildSummary(context);

        Assert.Multiple(() =>
        {
            Assert.That(summary, Does.Contain("msg_1").And.Contain("2000 bytes"));
            Assert.That(summary, Has.Length.LessThan(1000));
        });
    }

    [Test]
    public void Installer_Index_Sql_Is_Idempotent()
    {
        string sql = WebhooksModuleInstaller.BuildCreateIndexSql(WebhooksModuleInstaller.Indexes[0]);

        Assert.Multiple(() =>
        {
            Assert.That(sql, Does.Contain("IF OBJECT_ID(N'[KenticoLabsWebhooks_IncomingWebhook]') IS NOT NULL"));
            Assert.That(sql, Does.Contain("NOT EXISTS (SELECT 1 FROM sys.indexes WHERE [name] = N'IX_KenticoLabsWebhooks_IncomingWebhook_CodeName'"));
            Assert.That(sql, Does.Contain("CREATE UNIQUE NONCLUSTERED INDEX"));
        });
    }

    private static WebhookEnvelope CreateEnvelope() => new()
    {
        Id = "msg_abc",
        Type = "custom.order-shipped",
        Timestamp = new DateTimeOffset(2026, 11, 24, 10, 0, 0, TimeSpan.Zero),
        Data = JsonDocument.Parse("""{"orderId":42}""").RootElement,
        Source = new WebhookEventSource("acme.order", 42, null, "Order 42"),
        SequenceNumber = 7,
        OrderingKey = "order-42",
    };

    private sealed record EmailBody(string? Email);

    private sealed class SingleOnlyTransformer : IOutgoingWebhookTransformer
    {
        public Task<OutgoingWebhookRequest> TransformAsync(OutgoingWebhookContext context, CancellationToken cancellationToken) =>
            Task.FromResult(new OutgoingWebhookRequest(context.TargetUrl, context.Envelope.ToPayloadJson()));
    }
}
