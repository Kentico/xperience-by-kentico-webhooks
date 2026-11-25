using System.Net;
using System.Text;

using Kentico.Xperience.Labs.Webhooks.Admin;
using Kentico.Xperience.Labs.Webhooks.Admin.Data;
using Kentico.Xperience.Labs.Webhooks.Admin.Incoming;
using Kentico.Xperience.Labs.Webhooks.Admin.Incoming.Pipeline;
using Kentico.Xperience.Labs.Webhooks.Admin.Security;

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
    public void Processor_Headers_Leave_Out_Credentials()
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Authorization"] = "Bearer x",
            ["proxy-authorization"] = "Basic y",
            ["Cookie"] = "a=b",
            ["X-Partner-Key"] = "whk_secret",
            ["X-Request-Id"] = "req-1",
        };
        var webhook = IncomingTestData.Webhook(w => w with { AuthType = WebhookAuthType.ApiKey, ApiKeyHeaderName = "x-partner-key" });

        var queued = IncomingWebhookChecks.ProcessorHeaders(headers, webhook);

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
