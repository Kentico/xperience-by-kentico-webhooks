using System.Net;
using System.Text;
using System.Text.Json;

using Kentico.Xperience.Labs.Webhooks.Admin;
using Kentico.Xperience.Labs.Webhooks.Admin.Components;
using Kentico.Xperience.Labs.Webhooks.Admin.Data;
using Kentico.Xperience.Labs.Webhooks.Admin.Incoming;
using Kentico.Xperience.Labs.Webhooks.Admin.Incoming.Pipeline;
using Kentico.Xperience.Labs.Webhooks.Admin.Logging;
using Kentico.Xperience.Labs.Webhooks.Admin.Security;
using Kentico.Xperience.Labs.Webhooks.Admin.Transport;

using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Labs.Webhooks.Tests.Incoming;

internal static class IncomingTestData
{
    public static readonly DateTimeOffset Now = new(2026, 11, 24, 12, 0, 0, TimeSpan.Zero);

    public static readonly string Secret = StandardWebhooks.GenerateSecret();

    public static readonly string OtherSecret = StandardWebhooks.GenerateSecret();

    public static IncomingWebhookDefinition Webhook(Func<IncomingWebhookDefinition, IncomingWebhookDefinition>? change = null)
    {
        IpAllowlist.TryParse(null, out var allowlist, out _);
        var webhook = new IncomingWebhookDefinition
        {
            Id = 7,
            Guid = Guid.Parse("8b2f3c4d-0000-4000-8000-000000000007"),
            CodeName = "crm",
            Name = "CRM",
            EnabledHere = true,
            ProcessorCodeName = "test.processor",
            ProcessingMode = WebhookProcessingMode.Queued,
            AuthType = WebhookAuthType.StandardWebhooks,
            SigningSecret = Secret,
            IpAllowlist = allowlist,
        };

        return change is null ? webhook : change(webhook);
    }

    public static Dictionary<string, string> SignedHeaders(string body, string? secret = null, string messageId = "msg_1", DateTimeOffset? timestamp = null)
    {
        var ts = timestamp ?? Now;
        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [StandardWebhooks.HEADER_ID] = messageId,
            [StandardWebhooks.HEADER_TIMESTAMP] = StandardWebhooks.FormatTimestamp(ts),
            [StandardWebhooks.HEADER_SIGNATURE] = StandardWebhooks.Sign(messageId, ts, Encoding.UTF8.GetBytes(body), secret ?? Secret),
            ["Content-Type"] = "application/json",
        };
    }
}

public class IncomingAuthenticationTests
{
    private const string BODY = "{\"email\":\"a@b.c\"}";
    private static readonly TimeSpan tolerance = TimeSpan.FromMinutes(5);

    private static IncomingAuthResult Authenticate(IncomingWebhookDefinition webhook, Dictionary<string, string> headers, string body = BODY) =>
        IncomingWebhookChecks.Authenticate(webhook, headers, Encoding.UTF8.GetBytes(body), IncomingTestData.Now, IncomingTestData.Now.DateTime, tolerance);

    [Test]
    public void Valid_Signature_Passes() =>
        Assert.That(Authenticate(IncomingTestData.Webhook(), IncomingTestData.SignedHeaders(BODY)).Succeeded, Is.True);

    [Test]
    public void Changed_Body_Fails()
    {
        var result = Authenticate(IncomingTestData.Webhook(), IncomingTestData.SignedHeaders(BODY), "{\"email\":\"x@y.z\"}");

        Assert.Multiple(() =>
        {
            Assert.That(result.Succeeded, Is.False);
            Assert.That(result.Error, Does.Contain("No webhook-signature matches"));
        });
    }

    [Test]
    public void Wrong_Secret_Fails() =>
        Assert.That(Authenticate(IncomingTestData.Webhook(), IncomingTestData.SignedHeaders(BODY, IncomingTestData.OtherSecret)).Succeeded, Is.False);

    [Test]
    public void Missing_Headers_Fail()
    {
        var result = Authenticate(IncomingTestData.Webhook(), new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

        Assert.That(result.Error, Does.Contain("missing"));
    }

    [TestCase(-6, "older than")]
    [TestCase(6, "in the future")]
    public void Timestamp_Outside_Window_Fails(int minutes, string error)
    {
        var headers = IncomingTestData.SignedHeaders(BODY, timestamp: IncomingTestData.Now.AddMinutes(minutes));

        var result = Authenticate(IncomingTestData.Webhook(), headers);

        Assert.Multiple(() =>
        {
            Assert.That(result.Succeeded, Is.False);
            Assert.That(result.Error, Does.Contain(error));
        });
    }

    [Test]
    public void Timestamp_Inside_Window_Passes() =>
        Assert.That(Authenticate(IncomingTestData.Webhook(), IncomingTestData.SignedHeaders(BODY, timestamp: IncomingTestData.Now.AddMinutes(-4))).Succeeded, Is.True);

    [Test]
    public void Previous_Secret_Passes_Until_It_Expires()
    {
        var headers = IncomingTestData.SignedHeaders(BODY, IncomingTestData.OtherSecret);
        var rotating = IncomingTestData.Webhook(w => w with { SigningSecretPrevious = IncomingTestData.OtherSecret, SigningSecretPreviousExpiresWhen = IncomingTestData.Now.DateTime.AddHours(1) });
        var expired = rotating with { SigningSecretPreviousExpiresWhen = IncomingTestData.Now.DateTime.AddSeconds(-1) };

        Assert.Multiple(() =>
        {
            Assert.That(Authenticate(rotating, headers).Succeeded, Is.True);
            Assert.That(Authenticate(expired, headers).Succeeded, Is.False);
        });
    }

    [Test]
    public void No_Secret_Fails_With_Reason()
    {
        var none = IncomingTestData.Webhook(w => w with { SigningSecret = null });
        var undecryptable = none with { SigningSecretUndecryptable = true };

        Assert.Multiple(() =>
        {
            Assert.That(Authenticate(none, IncomingTestData.SignedHeaders(BODY)).Error, Does.Contain("no signing secret"));
            Assert.That(Authenticate(undecryptable, IncomingTestData.SignedHeaders(BODY)).Error, Does.Contain("cannot be decrypted"));
        });
    }

    [Test]
    public void Api_Key_Checks_Current_And_Previous_Hash()
    {
        string current = ApiKeyHasher.GenerateKey();
        string previous = ApiKeyHasher.GenerateKey();
        var webhook = IncomingTestData.Webhook(w => w with
        {
            AuthType = WebhookAuthType.ApiKey,
            ApiKeyHash = ApiKeyHasher.Hash(current),
            ApiKeyHashPrevious = ApiKeyHasher.Hash(previous),
            ApiKeyPreviousExpiresWhen = IncomingTestData.Now.DateTime.AddHours(1),
            ApiKeyHeaderName = "X-Partner-Key",
        });

        static Dictionary<string, string> Header(string name, string value) => new(StringComparer.OrdinalIgnoreCase) { [name] = value };

        Assert.Multiple(() =>
        {
            Assert.That(Authenticate(webhook, Header("x-partner-key", current)).Succeeded, Is.True);
            Assert.That(Authenticate(webhook, Header("X-Partner-Key", previous)).Succeeded, Is.True);
            Assert.That(Authenticate(webhook with { ApiKeyPreviousExpiresWhen = IncomingTestData.Now.DateTime.AddMinutes(-1) }, Header("X-Partner-Key", previous)).Succeeded, Is.False);
            Assert.That(Authenticate(webhook, Header("X-Partner-Key", "whk_wrong")).Error, Does.Contain("does not match"));
            Assert.That(Authenticate(webhook, Header("X-Api-Key", current)).Error, Does.Contain("X-Partner-Key header is missing"));
            Assert.That(Authenticate(webhook with { ApiKeyHash = null, ApiKeyHashPrevious = null }, Header("X-Partner-Key", current)).Error, Does.Contain("no API key"));
        });
    }
}

public class IncomingChecksTests
{
    [Test]
    public void Ip_Allowlist_Decisions()
    {
        IpAllowlist.TryParse("203.0.113.0/24", out var list, out _);
        var open = IncomingTestData.Webhook();
        var restricted = open with { IpAllowlist = list };
        var invalid = open with { IpAllowlist = null };

        Assert.Multiple(() =>
        {
            Assert.That(IncomingWebhookChecks.IsAddressAllowed(open, null), Is.True);
            Assert.That(IncomingWebhookChecks.IsAddressAllowed(restricted, IPAddress.Parse("203.0.113.9")), Is.True);
            Assert.That(IncomingWebhookChecks.IsAddressAllowed(restricted, IPAddress.Parse("198.51.100.1")), Is.False);
            Assert.That(IncomingWebhookChecks.IsAddressAllowed(restricted, null), Is.False);
            Assert.That(IncomingWebhookChecks.IsAddressAllowed(invalid, IPAddress.Loopback), Is.False);
        });
    }

    [Test]
    public void Message_Id_Comes_From_Webhook_Id_Or_Delivery_Header()
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["x-request-id"] = "req-1" };
        var both = new Dictionary<string, string>(headers, StringComparer.OrdinalIgnoreCase) { ["webhook-id"] = "msg_9" };
        string[] deliveryHeaders = ["X-Request-Id"];

        Assert.Multiple(() =>
        {
            Assert.That(IncomingWebhookChecks.ResolveMessageId(WebhookAuthType.ApiKey, headers, deliveryHeaders), Is.EqualTo("req-1"));
            Assert.That(IncomingWebhookChecks.ResolveMessageId(WebhookAuthType.ApiKey, both, deliveryHeaders), Is.EqualTo("msg_9"));
            Assert.That(IncomingWebhookChecks.ResolveMessageId(WebhookAuthType.StandardWebhooks, headers, deliveryHeaders), Is.Null);
            Assert.That(IncomingWebhookChecks.ResolveMessageId(WebhookAuthType.ApiKey, headers, []), Is.Null);
        });
    }

    [Test]
    public void Long_Message_Id_Is_Hashed()
    {
        var headers = new Dictionary<string, string> { ["webhook-id"] = new string('a', 300) };

        string? id = IncomingWebhookChecks.ResolveMessageId(WebhookAuthType.StandardWebhooks, headers, null);

        Assert.Multiple(() =>
        {
            Assert.That(id, Does.StartWith("sha256:"));
            Assert.That(id!, Has.Length.LessThanOrEqualTo(IncomingWebhookChecks.MAX_MESSAGE_ID_LENGTH));
        });
    }

    [Test]
    public void Inline_Outcomes_Map_To_Responses()
    {
        var success = IncomingWebhookChecks.MapInlineOutcome(IncomingProcessingOutcome.FromResult(IncomingWebhookResult.Success(201, "{\"ok\":true}")));
        var rejected = IncomingWebhookChecks.MapInlineOutcome(IncomingProcessingOutcome.FromResult(IncomingWebhookResult.Rejected(422, "bad email")));
        var retry = IncomingWebhookChecks.MapInlineOutcome(IncomingProcessingOutcome.FromResult(IncomingWebhookResult.RetryLater("db busy", TimeSpan.FromSeconds(30))));
        var failed = IncomingWebhookChecks.MapInlineOutcome(IncomingProcessingOutcome.Failure("InvalidOperationException: secret detail"));
        var timeout = IncomingWebhookChecks.MapInlineOutcome(IncomingProcessingOutcome.Timeout(TimeSpan.FromSeconds(30)));

        Assert.Multiple(() =>
        {
            Assert.That((success.Response.StatusCode, success.Response.Body, success.Status, success.Error), Is.EqualTo((201, "{\"ok\":true}", WebhookCallStatus.Succeeded, (string?)null)));
            Assert.That((rejected.Response.StatusCode, rejected.Status, rejected.Error), Is.EqualTo((422, WebhookCallStatus.Rejected, "bad email")));
            Assert.That(rejected.Response.Body, Does.Contain("bad email"));
            Assert.That((retry.Response.StatusCode, retry.Response.RetryAfter, retry.Status, retry.Error), Is.EqualTo((503, TimeSpan.FromSeconds(30), WebhookCallStatus.Failed, "db busy")));
            Assert.That(retry.Response.Body, Does.Not.Contain("db busy"));
            Assert.That((failed.Response.StatusCode, failed.Status), Is.EqualTo((500, WebhookCallStatus.Failed)));
            Assert.That(failed.Response.Body, Does.Not.Contain("secret detail"));
            Assert.That(failed.Error, Does.Contain("secret detail"));
            Assert.That((timeout.Response.StatusCode, timeout.Status), Is.EqualTo((503, WebhookCallStatus.Failed)));
        });
    }

    [Test]
    public void Timestamp_Falls_Back_To_Received_Time()
    {
        var received = IncomingTestData.Now;
        var headers = new Dictionary<string, string> { ["webhook-timestamp"] = "1700000000" };

        Assert.Multiple(() =>
        {
            Assert.That(IncomingWebhookChecks.ResolveTimestamp(headers, received), Is.EqualTo(DateTimeOffset.FromUnixTimeSeconds(1700000000)));
            Assert.That(IncomingWebhookChecks.ResolveTimestamp(new Dictionary<string, string>(), received), Is.EqualTo(received));
            Assert.That(IncomingWebhookChecks.ResolveTimestamp(new Dictionary<string, string> { ["webhook-timestamp"] = "x" }, received), Is.EqualTo(received));
        });
    }

    [Test]
    public void Rate_Limiter_Is_Per_Webhook()
    {
        using var limiter = new IncomingWebhookRateLimiter();
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();

        bool[] results = [.. Enumerable.Range(0, 4).Select(i => limiter.TryAcquire(a, 3, out _))];
        bool denied = limiter.TryAcquire(a, 3, out var retryAfter);

        Assert.Multiple(() =>
        {
            Assert.That(results, Is.EqualTo(new[] { true, true, true, false }));
            Assert.That(denied, Is.False);
            Assert.That(retryAfter, Is.GreaterThan(TimeSpan.Zero));
            Assert.That(limiter.TryAcquire(b, 3, out _), Is.True);
        });
    }
}

public class IncomingQueueTests
{
    private static readonly WebhookIncomingOptions options = new() { MaxAttempts = 3, BackoffBase = TimeSpan.FromSeconds(10), BackoffMax = TimeSpan.FromMinutes(10) };

    [Test]
    public void Success_And_Rejection_Complete_The_Message()
    {
        var success = IncomingWebhookQueueProcessor.Decide(IncomingProcessingOutcome.FromResult(IncomingWebhookResult.Success()), 1, options, 0.5);
        var rejected = IncomingWebhookQueueProcessor.Decide(IncomingProcessingOutcome.FromResult(IncomingWebhookResult.Rejected(400, "no")), 3, options, 0.5);

        Assert.Multiple(() =>
        {
            Assert.That((success.Action, success.Status), Is.EqualTo((IncomingQueueAction.Complete, WebhookCallStatus.Succeeded)));
            Assert.That((rejected.Action, rejected.Status), Is.EqualTo((IncomingQueueAction.Complete, WebhookCallStatus.Rejected)));
        });
    }

    [Test]
    public void Failures_Retry_With_Backoff_Then_Dead_Letter()
    {
        var first = IncomingWebhookQueueProcessor.Decide(IncomingProcessingOutcome.Failure("boom"), 1, options, 0.5);
        var second = IncomingWebhookQueueProcessor.Decide(IncomingProcessingOutcome.Timeout(TimeSpan.FromSeconds(1)), 2, options, 0.5);
        var last = IncomingWebhookQueueProcessor.Decide(IncomingProcessingOutcome.Failure("boom"), 3, options, 0.5);

        Assert.Multiple(() =>
        {
            Assert.That((first.Action, first.Delay), Is.EqualTo((IncomingQueueAction.Retry, TimeSpan.FromSeconds(10))));
            Assert.That((second.Action, second.Delay), Is.EqualTo((IncomingQueueAction.Retry, TimeSpan.FromSeconds(20))));
            Assert.That((last.Action, last.Status), Is.EqualTo((IncomingQueueAction.DeadLetter, WebhookCallStatus.Failed)));
        });
    }

    [Test]
    public void Retry_Later_Uses_The_Requested_Delay_Up_To_Seven_Days()
    {
        var requested = IncomingWebhookQueueProcessor.Decide(IncomingProcessingOutcome.FromResult(IncomingWebhookResult.RetryLater("busy", TimeSpan.FromMinutes(3))), 1, options, 0.5);
        var clamped = IncomingWebhookQueueProcessor.Decide(IncomingProcessingOutcome.FromResult(IncomingWebhookResult.RetryLater("busy", TimeSpan.FromDays(30))), 1, options, 0.5);

        Assert.Multiple(() =>
        {
            Assert.That(requested.Delay, Is.EqualTo(TimeSpan.FromMinutes(3)));
            Assert.That(clamped.Delay, Is.EqualTo(TimeSpan.FromDays(7)));
        });
    }

    [TestCase(false, 100_000, 100_000, 1000, false)]
    [TestCase(true, 500, 800, 1000, false)]
    [TestCase(true, 1001, 1500, 1000, true)]
    [TestCase(true, 500, IncomingPayloadStore.MAX_AZURE_MESSAGE_CHARS + 1, 100_000, true)]
    public void Large_Bodies_Go_To_Blob_Storage_When_Available(bool blobAvailable, int bodyLength, int messageLength, int threshold, bool expected) =>
        Assert.That(IncomingPayloadStore.UseBlob(blobAvailable, bodyLength, messageLength, threshold), Is.EqualTo(expected));

    [Test]
    public void Queued_Headers_Leave_Out_Credentials()
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Authorization"] = "Bearer x",
            ["X-Partner-Key"] = "whk_secret",
            ["X-Request-Id"] = "req-1",
        };
        var webhook = IncomingTestData.Webhook(w => w with { AuthType = WebhookAuthType.ApiKey, ApiKeyHeaderName = "x-partner-key" });

        var queued = IncomingPayloadStore.QueuedHeaders(headers, webhook);

        Assert.That(queued.Keys, Is.EquivalentTo(new[] { "X-Request-Id" }));
    }

    [Test]
    public void Queue_Message_Round_Trips()
    {
        var message = new IncomingQueueMessage
        {
            WebhookId = 7,
            WebhookGuid = Guid.NewGuid(),
            MessageId = "msg_1",
            Timestamp = IncomingTestData.Now,
            ReceivedWhen = IncomingTestData.Now,
            ContentType = "application/json",
            Headers = new() { ["webhook-id"] = "msg_1" },
            Body = Convert.ToBase64String("{}"u8.ToArray()),
            BodyLength = 2,
        };

        var parsed = IncomingQueueMessage.TryParse(message.ToJson());

        Assert.Multiple(() =>
        {
            Assert.That(parsed, Is.Not.Null);
            Assert.That(parsed!.MessageId, Is.EqualTo("msg_1"));
            Assert.That(parsed.Headers["webhook-id"], Is.EqualTo("msg_1"));
            Assert.That(parsed.Body, Is.EqualTo(message.Body));
            Assert.That(IncomingQueueMessage.TryParse("42"), Is.Null);
            Assert.That(IncomingQueueMessage.TryParse("{\"version\":1}"), Is.Null);
            Assert.That(IncomingQueueMessage.TryParse("not json"), Is.Null);
        });
    }

    [Test]
    public void Options_Require_Visibility_Timeout_Above_Processor_Timeout()
    {
        var value = new KenticoLabsWebhooksOptions();
        value.Incoming.ProcessorTimeout = TimeSpan.FromMinutes(5);

        var result = new KenticoLabsWebhooksOptionsValidator().Validate(null, value);

        Assert.That(result.FailureMessage, Does.Contain("VisibilityTimeout must be longer than ProcessorTimeout"));
    }
}

public class IncomingWebhookRequestHandlerTests
{
    private const string BODY = "{\"email\":\"a@b.c\"}";

    private Harness harness = null!;

    [SetUp]
    public void SetUp() => harness = new Harness();

    [Test]
    public async Task Unknown_Webhook_Is_404_Without_Call_Log()
    {
        var response = await harness.Handle(Guid.NewGuid());

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(404));
            Assert.That(response.Body, Is.Null);
            Assert.That(harness.CallLog.Entries, Is.Empty);
        });
    }

    [Test]
    public async Task Disabled_Webhook_Is_404_And_Logged()
    {
        harness.Webhook = harness.Webhook with { EnabledHere = false };

        var response = await harness.Handle();

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(404));
            Assert.That(harness.CallLog.Single.Status, Is.EqualTo(WebhookCallStatus.Rejected));
            Assert.That(harness.Store.LastCalls.Single().Status, Is.EqualTo(WebhookCallStatus.Rejected));
        });
    }

    [Test]
    public async Task Declared_Size_Is_Checked_Before_The_Rate_Limit()
    {
        harness.Webhook = harness.Webhook with { MaxPayloadBytes = 10 };
        harness.RateLimiter.Allow = false;

        var response = await harness.Handle(contentLength: 11);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(413));
            Assert.That(harness.RateLimiter.Calls, Is.Zero);
        });
    }

    [Test]
    public async Task Rate_Limit_Is_Checked_Before_Reading_And_Authenticating()
    {
        harness.RateLimiter.Allow = false;

        var response = await harness.Handle(headers: []);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(429));
            Assert.That(response.RetryAfter, Is.EqualTo(TimeSpan.FromSeconds(42)));
            Assert.That(harness.BodyReads, Is.Zero);
            Assert.That(harness.CallLog.Single.Status, Is.EqualTo(WebhookCallStatus.RateLimited));
            Assert.That(harness.CallLog.Single.IncludeDetails, Is.False);
        });
    }

    [Test]
    public async Task Body_Over_The_Limit_Is_413()
    {
        harness.Webhook = harness.Webhook with { MaxPayloadBytes = 5 };

        var response = await harness.Handle(contentLength: null);

        Assert.That(response.StatusCode, Is.EqualTo(413));
    }

    [Test]
    public async Task Bad_Signature_Is_401_Before_The_Ip_Check()
    {
        IpAllowlist.TryParse("203.0.113.0/24", out var list, out _);
        harness.Webhook = harness.Webhook with { IpAllowlist = list };

        var response = await harness.Handle(headers: IncomingTestData.SignedHeaders(BODY, IncomingTestData.OtherSecret));

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(401));
            Assert.That(response.Body, Does.Contain("Authentication failed"));
            Assert.That(harness.CallLog.Single.Error, Does.Contain("No webhook-signature matches"));
            Assert.That(harness.CallLog.Single.MessageId, Is.EqualTo("msg_1"));
        });
    }

    [Test]
    public async Task Address_Outside_The_Allowlist_Is_403()
    {
        IpAllowlist.TryParse("203.0.113.0/24", out var list, out _);
        harness.Webhook = harness.Webhook with { IpAllowlist = list };

        var response = await harness.Handle(remote: IPAddress.Parse("198.51.100.1"));

        Assert.That(response.StatusCode, Is.EqualTo(403));
    }

    [Test]
    public async Task Queued_Call_Is_Enqueued_And_Answered_202()
    {
        var response = await harness.Handle();

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(202));
            Assert.That(JsonDocument.Parse(response.Body!).RootElement.GetProperty("messageId").GetString(), Is.EqualTo("msg_1"));
            Assert.That(harness.Inbox.Enqueued, Has.Count.EqualTo(1));
            Assert.That(harness.Runner.Runs, Is.Zero);
            Assert.That(harness.CallLog.Single.Status, Is.EqualTo(WebhookCallStatus.Succeeded));
            Assert.That(harness.CallLog.Single.HttpStatusCode, Is.EqualTo(202));
        });
    }

    [Test]
    public async Task Enqueue_Failure_Is_503()
    {
        harness.Inbox.Fail = true;

        var response = await harness.Handle();

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(503));
            Assert.That(harness.CallLog.Single.Status, Is.EqualTo(WebhookCallStatus.Failed));
        });
    }

    [Test]
    public async Task Inline_Call_Returns_The_Processor_Result()
    {
        harness.Webhook = harness.Webhook with { ProcessingMode = WebhookProcessingMode.Inline };
        harness.Runner.Outcome = IncomingProcessingOutcome.FromResult(IncomingWebhookResult.Success(200, "{\"created\":true}"));

        var response = await harness.Handle();

        Assert.Multiple(() =>
        {
            Assert.That((response.StatusCode, response.Body), Is.EqualTo((200, "{\"created\":true}")));
            Assert.That(harness.Runner.LastContext!.IsQueued, Is.False);
            Assert.That(harness.Runner.LastContext.MessageId, Is.EqualTo("msg_1"));
            Assert.That(harness.Inbox.Enqueued, Is.Empty);
        });
    }

    [Test]
    public async Task Accepted_Message_Id_Is_A_Duplicate()
    {
        harness.Store.Accepted.Add((7, "msg_1"));

        var response = await harness.Handle();

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(200));
            Assert.That(response.Body, Does.Contain("\"duplicate\":true"));
            Assert.That(harness.Inbox.Enqueued, Is.Empty);
            Assert.That(harness.CallLog.Single.Status, Is.EqualTo(WebhookCallStatus.Duplicate));
        });
    }

    [Test]
    public async Task Message_In_Flight_Is_409()
    {
        harness.InFlight.TryStart(7, "msg_1");

        var response = await harness.Handle();

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(409));
            Assert.That(harness.CallLog.Single.Status, Is.EqualTo(WebhookCallStatus.Duplicate));
        });
    }

    [Test]
    public async Task In_Flight_Entry_Is_Released()
    {
        await harness.Handle();

        Assert.That(harness.InFlight.TryStart(7, "msg_1"), Is.True);
    }

    [Test]
    public async Task Unregistered_Processor_Is_503()
    {
        harness.Webhook = harness.Webhook with { ProcessorCodeName = "missing" };

        var response = await harness.Handle();

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(503));
            Assert.That(harness.CallLog.Single.Error, Does.Contain("missing"));
        });
    }

    [Test]
    public async Task Api_Key_Header_Is_Redacted_In_The_Call_Log()
    {
        string key = ApiKeyHasher.GenerateKey();
        harness.Webhook = harness.Webhook with { AuthType = WebhookAuthType.ApiKey, ApiKeyHash = ApiKeyHasher.Hash("whk_other"), ApiKeyHeaderName = "X-Partner-Key" };

        var response = await harness.Handle(headers: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["X-Partner-Key"] = key });

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(401));
            Assert.That(harness.CallLog.Single.RequestHeaders!.Single().Value, Is.EqualTo(WebhookCallLogRedactor.REDACTED));
        });
    }

    private sealed class Harness
    {
        public IncomingWebhookDefinition Webhook { get; set; } = IncomingTestData.Webhook();

        public FakeRateLimiter RateLimiter { get; } = new();

        public FakeStore Store { get; } = new();

        public IncomingWebhookInFlight InFlight { get; } = new();

        public FakeRunner Runner { get; } = new();

        public FakeInbox Inbox { get; } = new();

        public FakeCallLog CallLog { get; } = new();

        public int BodyReads { get; private set; }

        public Task<IncomingWebhookResponse> Handle(Guid? guid = null, Dictionary<string, string>? headers = null, long? contentLength = -1, IPAddress? remote = null)
        {
            var registry = new WebhookComponentRegistry([new WebhookComponentDescriptor(WebhookComponentKind.IncomingProcessor, "test.processor", "Test", typeof(LogWebhookProcessor), null)]);
            var options = new KenticoLabsWebhooksOptions();
            options.Incoming.DeliveryIdHeaders = [.. WebhookIncomingOptions.DefaultDeliveryIdHeaders];
            var handler = new IncomingWebhookRequestHandler(
                new FakeCache(() => Webhook),
                RateLimiter,
                Store,
                InFlight,
                registry,
                Runner,
                new InlinePayloads(),
                Inbox,
                CallLog,
                new StaticOptionsMonitor(options),
                new NullLogger(),
                new FixedTimeProvider(IncomingTestData.Now));

            byte[] body = Encoding.UTF8.GetBytes(BODY);
            var request = new IncomingWebhookRequest
            {
                WebhookGuid = guid ?? Webhook.Guid,
                Url = "https://example.test/webhooks/in/x",
                Headers = headers ?? IncomingTestData.SignedHeaders(BODY),
                ContentLength = contentLength == -1 ? body.Length : contentLength,
                ContentType = "application/json",
                RemoteIpAddress = remote ?? IPAddress.Parse("203.0.113.5"),
                ReadBodyAsync = (max, _) =>
                {
                    BodyReads++;
                    return Task.FromResult(body.Length > max ? null : body);
                },
            };

            return handler.HandleAsync(request, CancellationToken.None);
        }
    }

    private sealed class FakeCache(Func<IncomingWebhookDefinition> webhook) : IIncomingWebhookCache
    {
        public IncomingWebhookDefinition? Find(Guid webhookGuid) => webhook() is var w && w.Guid == webhookGuid ? w : null;
    }

    private sealed class FakeRateLimiter : IIncomingWebhookRateLimiter
    {
        public bool Allow { get; set; } = true;

        public int Calls { get; private set; }

        public bool TryAcquire(Guid webhookGuid, int permitsPerMinute, out TimeSpan? retryAfter)
        {
            Calls++;
            retryAfter = Allow ? null : TimeSpan.FromSeconds(42);
            return Allow;
        }
    }

    private sealed class FakeStore : IIncomingWebhookStore
    {
        public HashSet<(int, string)> Accepted { get; } = [];

        public List<(int WebhookId, WebhookCallStatus Status)> LastCalls { get; } = [];

        public bool IsAccepted(int webhookId, string messageId) => Accepted.Contains((webhookId, messageId));

        public void UpdateLastCall(int webhookId, DateTime? when, WebhookCallStatus status) => LastCalls.Add((webhookId, status));
    }

    private sealed class FakeRunner : IIncomingWebhookProcessorRunner
    {
        public IncomingProcessingOutcome Outcome { get; set; } = IncomingProcessingOutcome.FromResult(IncomingWebhookResult.Success());

        public int Runs { get; private set; }

        public IncomingWebhookContext? LastContext { get; private set; }

        public Task<IncomingProcessingOutcome> RunAsync(IncomingWebhookDefinition webhook, IncomingWebhookContext context, CancellationToken cancellationToken)
        {
            Runs++;
            LastContext = context;
            return Task.FromResult(Outcome);
        }
    }

    private sealed class InlinePayloads : IIncomingPayloadStore
    {
        public Task<string> CreateMessageAsync(IncomingWebhookDefinition webhook, IncomingWebhookContext context, DateTimeOffset receivedWhen, CancellationToken cancellationToken) =>
            Task.FromResult(new IncomingQueueMessage
            {
                WebhookId = webhook.Id,
                WebhookGuid = webhook.Guid,
                MessageId = context.MessageId,
                Timestamp = context.Timestamp,
                ReceivedWhen = receivedWhen,
                Body = Convert.ToBase64String(context.Body.Span),
            }.ToJson());

        public Task<byte[]?> ReadBodyAsync(IncomingQueueMessage message, CancellationToken cancellationToken) => Task.FromResult<byte[]?>(Convert.FromBase64String(message.Body!));

        public Task DeleteBodyAsync(IncomingQueueMessage message, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class FakeInbox : IWebhookInbox
    {
        public List<string> Enqueued { get; } = [];

        public bool Fail { get; set; }

        public Task EnqueueAsync(IReadOnlyCollection<string> messages, TimeSpan? visibilityDelay = null, CancellationToken cancellationToken = default)
        {
            if (Fail)
            {
                throw new InvalidOperationException("Queue down.");
            }
            Enqueued.AddRange(messages);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<WebhookQueueMessage>> ReceiveAsync(int maxMessages, TimeSpan visibilityTimeout, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<WebhookQueueMessage>>([]);

        public Task CompleteAsync(WebhookQueueMessage message, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task AbandonAsync(WebhookQueueMessage message, TimeSpan delay, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task DeadLetterAsync(WebhookQueueMessage message, string reason, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class FakeCallLog : IWebhookCallLogWriter
    {
        public List<WebhookCallLogEntry> Entries { get; } = [];

        public WebhookCallLogEntry Single => Entries.Single();

        public int Write(WebhookCallLogEntry entry)
        {
            Entries.Add(entry);
            return Entries.Count;
        }
    }

    private sealed class NullLogger : IWebhooksEventLogger
    {
        public void LogInformation(string eventCode, string description) { }

        public void LogWarning(string eventCode, string description) { }

        public void LogError(string eventCode, string description) { }

        public void LogException(string eventCode, Exception exception, string? description = null) { }
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private sealed class StaticOptionsMonitor(KenticoLabsWebhooksOptions value) : IOptionsMonitor<KenticoLabsWebhooksOptions>
    {
        public KenticoLabsWebhooksOptions CurrentValue => value;

        public KenticoLabsWebhooksOptions Get(string? name) => value;

        public IDisposable? OnChange(Action<KenticoLabsWebhooksOptions, string?> listener) => null;
    }
}
