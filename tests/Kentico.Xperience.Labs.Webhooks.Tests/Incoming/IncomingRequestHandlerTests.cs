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
    public async Task Disabled_Webhook_Is_The_Same_404_With_A_Summary_Row()
    {
        harness.Webhook = harness.Webhook with { EnabledHere = false };

        var response = await harness.Handle();

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(404));
            Assert.That(response.Body, Is.Null);
            Assert.That(harness.BodyReads, Is.Zero);
            Assert.That(harness.CallLog.Single.Status, Is.EqualTo(WebhookCallStatus.Rejected));
            Assert.That(harness.CallLog.Single.IncludeDetails, Is.False);
            Assert.That(harness.Store.LastCalls, Is.Empty);
        });
    }

    [Test]
    public async Task Ip_Allowlist_Is_Checked_Before_Authentication_And_Reading()
    {
        IpAllowlist.TryParse("203.0.113.0/24", out var list, out _);
        harness.Webhook = harness.Webhook with { IpAllowlist = list };

        var response = await harness.Handle(headers: [], remote: IPAddress.Parse("198.51.100.1"));

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(403));
            Assert.That(harness.BodyReads, Is.Zero);
            Assert.That(harness.CallLog.Single.Error, Does.Contain("198.51.100.1"));
            Assert.That(harness.Store.LastCalls, Is.Empty);
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task Missing_Or_Expired_Headers_Are_401_Without_Reading_The_Body(bool expired)
    {
        var headers = expired ? IncomingTestData.SignedHeaders(BODY, timestamp: IncomingTestData.Now.AddMinutes(-10)) : [];

        var response = await harness.Handle(headers: headers);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(401));
            Assert.That(response.Body, Does.Not.Contain("timestamp"));
            Assert.That(harness.BodyReads, Is.Zero);
            Assert.That(harness.ClientLimiter.Acquired, Is.Zero);
            Assert.That(harness.CallLog.Single.Error, Does.Contain(expired ? "older than the allowed" : "is missing"));
        });
    }

    [Test]
    public async Task Bad_Signature_Is_401_With_A_Summary_Row_And_No_Last_Call()
    {
        var response = await harness.Handle(headers: IncomingTestData.SignedHeaders(BODY, IncomingTestData.OtherSecret));

        var row = harness.CallLog.Single;
        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(401));
            Assert.That(response.Body, Does.Contain("Authentication failed"));
            Assert.That(row.Error, Does.Contain("No webhook-signature matches"));
            Assert.That(row.MessageId, Is.EqualTo("msg_1"));
            Assert.That(row.IncludeDetails, Is.False);
            Assert.That(row.RequestHeaders, Is.Null);
            Assert.That(row.RequestBody.IsEmpty, Is.True);
            Assert.That(harness.Store.LastCalls, Is.Empty);
            Assert.That(harness.ClientLimiter.Released, Is.Zero);
        });
    }

    [Test]
    public async Task Unauthenticated_Rejections_Are_Logged_Once_Per_Reason_And_Minute()
    {
        var wrong = IncomingTestData.SignedHeaders(BODY, IncomingTestData.OtherSecret);

        await harness.Handle(headers: wrong);
        await harness.Handle(headers: wrong);
        await harness.Handle(headers: wrong);
        await harness.Handle(headers: []);
        harness.Time.Advance(TimeSpan.FromMinutes(1));
        await harness.Handle(headers: wrong);

        Assert.Multiple(() =>
        {
            Assert.That(harness.CallLog.Entries, Has.Count.EqualTo(3));
            Assert.That(harness.CallLog.Entries[1].Error, Does.Contain("is missing"));
            Assert.That(harness.CallLog.Entries[2].Error, Does.Contain("2 more calls rejected for the same reason"));
        });
    }

    [Test]
    public async Task Declared_Size_Is_Checked_Before_Reading()
    {
        harness.Webhook = harness.Webhook with { MaxPayloadBytes = 10 };

        var response = await harness.Handle(contentLength: 11);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(413));
            Assert.That(harness.BodyReads, Is.Zero);
            Assert.That(harness.ClientLimiter.Acquired, Is.Zero);
            Assert.That(harness.RateLimiter.Calls, Is.Zero);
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
    public async Task Slow_Body_Is_408()
    {
        harness.Options.Incoming.BodyReadTimeout = TimeSpan.FromMilliseconds(50);
        harness.ReadBody = async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return null;
        };

        var response = await harness.Handle();

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(408));
            Assert.That(harness.CallLog.Single.IncludeDetails, Is.False);
        });
    }

    [Test]
    public async Task Unreadable_Body_Is_400()
    {
        harness.ReadBody = (_, _) => throw new IOException("Unexpected end of request content.");

        var response = await harness.Handle();

        Assert.That(response.StatusCode, Is.EqualTo(400));
    }

    [Test]
    public async Task Client_Limit_Is_Checked_Before_Reading()
    {
        harness.ClientLimiter.Allow = false;

        var response = await harness.Handle();

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(429));
            Assert.That(response.RetryAfter, Is.EqualTo(TimeSpan.FromSeconds(30)));
            Assert.That(harness.BodyReads, Is.Zero);
            Assert.That(harness.CallLog.Single.Status, Is.EqualTo(WebhookCallStatus.RateLimited));
            Assert.That(harness.CallLog.Single.Error, Does.Contain("203.0.113.5"));
            Assert.That(harness.Store.LastCalls, Is.Empty);
        });
    }

    [Test]
    public async Task Client_Permit_Is_Given_Back_When_The_Signature_Is_Valid()
    {
        await harness.Handle();

        Assert.Multiple(() =>
        {
            Assert.That(harness.ClientLimiter.Acquired, Is.EqualTo(1));
            Assert.That(harness.ClientLimiter.Released, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task Client_Limit_Off_Is_Not_Checked()
    {
        harness.Options.Incoming.UnauthenticatedRateLimitPerMinute = 0;
        harness.ClientLimiter.Allow = false;

        var response = await harness.Handle();

        Assert.That(response.StatusCode, Is.EqualTo(202));
    }

    [Test]
    public async Task Webhook_Rate_Limit_Counts_Authenticated_Calls_Only()
    {
        harness.RateLimiter.Allow = false;

        var unauthenticated = await harness.Handle(headers: IncomingTestData.SignedHeaders(BODY, IncomingTestData.OtherSecret));
        var authenticated = await harness.Handle();

        Assert.Multiple(() =>
        {
            Assert.That(unauthenticated.StatusCode, Is.EqualTo(401));
            Assert.That(authenticated.StatusCode, Is.EqualTo(429));
            Assert.That(authenticated.RetryAfter, Is.EqualTo(TimeSpan.FromSeconds(42)));
            Assert.That(harness.RateLimiter.Calls, Is.EqualTo(1));
            Assert.That(harness.CallLog.Entries[1].Status, Is.EqualTo(WebhookCallStatus.RateLimited));
            Assert.That(harness.CallLog.Entries[1].IncludeDetails, Is.False);
            Assert.That(harness.Store.LastCalls.Single().Status, Is.EqualTo(WebhookCallStatus.RateLimited));
        });
    }

    [Test]
    public async Task Api_Key_Calls_Skip_The_Client_Limit_And_Are_Rate_Limited_Before_Reading()
    {
        string key = ApiKeyHasher.GenerateKey();
        harness.Webhook = harness.Webhook with { AuthType = WebhookAuthType.ApiKey, ApiKeyHash = ApiKeyHasher.Hash(key) };
        harness.RateLimiter.Allow = false;

        var response = await harness.Handle(headers: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["X-Api-Key"] = key });

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(429));
            Assert.That(harness.BodyReads, Is.Zero);
            Assert.That(harness.ClientLimiter.Acquired, Is.Zero);
        });
    }

    [Test]
    public async Task Wrong_Api_Key_Is_401_Without_Headers_In_The_Call_Log()
    {
        harness.Webhook = harness.Webhook with { AuthType = WebhookAuthType.ApiKey, ApiKeyHash = ApiKeyHasher.Hash("whk_other"), ApiKeyHeaderName = "X-Partner-Key" };

        var response = await harness.Handle(headers: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["X-Partner-Key"] = ApiKeyHasher.GenerateKey() });

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(401));
            Assert.That(harness.BodyReads, Is.Zero);
            Assert.That(harness.CallLog.Single.RequestHeaders, Is.Null);
        });
    }

    [Test]
    public async Task Api_Key_Header_Is_Redacted_In_The_Call_Log()
    {
        string key = ApiKeyHasher.GenerateKey();
        harness.Webhook = harness.Webhook with { AuthType = WebhookAuthType.ApiKey, ApiKeyHash = ApiKeyHasher.Hash(key), ApiKeyHeaderName = "X-Partner-Key", ProcessorCodeName = "missing" };

        var response = await harness.Handle(headers: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["X-Partner-Key"] = key });

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(503));
            Assert.That(harness.CallLog.Single.RequestHeaders!.Single().Value, Is.EqualTo(WebhookCallLogRedactor.REDACTED));
        });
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
            Assert.That(harness.Store.LastCalls.Single().Status, Is.EqualTo(WebhookCallStatus.Succeeded));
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
    public async Task Inline_Processor_Gets_No_Credential_Headers()
    {
        harness.Webhook = harness.Webhook with { ProcessingMode = WebhookProcessingMode.Inline };
        var headers = IncomingTestData.SignedHeaders(BODY);
        headers["Authorization"] = "Bearer x";
        headers["Cookie"] = "session=1";
        headers["Proxy-Authorization"] = "Basic y";

        await harness.Handle(headers: headers);

        Assert.Multiple(() =>
        {
            Assert.That(harness.Runner.LastContext!.Headers.Keys, Does.Not.Contain("Authorization").And.Not.Contain("Cookie").And.Not.Contain("Proxy-Authorization"));
            Assert.That(harness.Runner.LastContext.Headers.Keys, Does.Contain(StandardWebhooks.HEADER_SIGNATURE));
        });
    }

    [Test]
    public async Task Sender_Message_Id_Is_Claimed_And_The_Claim_Row_Completed()
    {
        var response = await harness.Handle();

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(202));
            Assert.That(harness.Store.Claims, Is.EqualTo(new[] { (7, "msg_1") }));
            Assert.That(harness.CallLog.Single.CallLogId, Is.EqualTo(FakeStore.CLAIM_ID));
            Assert.That(harness.Store.FinishedClaims, Is.Empty);
        });
    }

    [Test]
    public async Task Claim_Is_Finished_When_The_Row_Cannot_Be_Written()
    {
        harness.CallLog.Fail = true;

        await harness.Handle();

        Assert.That(harness.Store.FinishedClaims, Is.EqualTo(new[] { (FakeStore.CLAIM_ID, WebhookCallStatus.Succeeded) }));
    }

    [Test]
    public async Task Call_Without_Message_Id_Is_Not_Claimed()
    {
        harness.Webhook = harness.Webhook with { AuthType = WebhookAuthType.ApiKey, ApiKeyHash = ApiKeyHasher.Hash("whk_k") };

        var response = await harness.Handle(headers: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["X-Api-Key"] = "whk_k" });

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(202));
            Assert.That(harness.Store.Claims, Is.Empty);
            Assert.That(harness.CallLog.Single.CallLogId, Is.Null);
        });
    }

    [Test]
    public async Task Accepted_Message_Id_Is_A_Duplicate()
    {
        harness.Store.ClaimResult = IncomingClaimResult.Accepted;

        var response = await harness.Handle();

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(200));
            Assert.That(response.Body, Does.Contain("\"duplicate\":true"));
            Assert.That(harness.Inbox.Enqueued, Is.Empty);
            Assert.That(harness.CallLog.Single.Status, Is.EqualTo(WebhookCallStatus.Duplicate));
            Assert.That(harness.CallLog.Single.CallLogId, Is.Null);
        });
    }

    [Test]
    public async Task Message_Claimed_Elsewhere_Is_409()
    {
        harness.Store.ClaimResult = IncomingClaimResult.InProgress;

        var response = await harness.Handle();

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(409));
            Assert.That(harness.Inbox.Enqueued, Is.Empty);
            Assert.That(harness.CallLog.Single.Status, Is.EqualTo(WebhookCallStatus.Duplicate));
        });
    }

    [Test]
    public async Task Message_In_Flight_Here_Is_409_Without_A_Database_Claim()
    {
        harness.InFlight.TryStart(7, "msg_1");

        var response = await harness.Handle();

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(409));
            Assert.That(harness.Store.Claims, Is.Empty);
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
    public async Task In_Flight_Entry_Is_Kept_Until_A_Timed_Out_Processor_Ends()
    {
        var processor = new TaskCompletionSource();
        harness.Webhook = harness.Webhook with { ProcessingMode = WebhookProcessingMode.Inline };
        harness.Runner.Outcome = IncomingProcessingOutcome.Timeout(TimeSpan.FromSeconds(1)) with { StillRunning = processor.Task };

        var response = await harness.Handle();
        bool freeWhileRunning = harness.InFlight.TryStart(7, "msg_1");
        processor.SetResult();
        bool freeAfter = harness.InFlight.TryStart(7, "msg_1");

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(503));
            Assert.That(freeWhileRunning, Is.False);
            Assert.That(freeAfter, Is.True);
            Assert.That(harness.CallLog.Single.Status, Is.EqualTo(WebhookCallStatus.Failed));
        });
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

    private sealed class Harness
    {
        public IncomingWebhookDefinition Webhook { get; set; } = IncomingTestData.Webhook();

        public KenticoLabsWebhooksOptions Options { get; } = new();

        public ManualTimeProvider Time { get; } = new(IncomingTestData.Now);

        public FakeRateLimiter RateLimiter { get; } = new();

        public FakeClientLimiter ClientLimiter { get; } = new();

        public FakeStore Store { get; } = new();

        public IncomingWebhookInFlight InFlight { get; } = new();

        public FakeRunner Runner { get; } = new();

        public FakeInbox Inbox { get; } = new();

        public FakeCallLog CallLog { get; } = new();

        public int BodyReads { get; private set; }

        public Func<int, CancellationToken, Task<byte[]?>>? ReadBody { get; set; }

        private readonly IncomingRejectLogThrottle rejectLog;

        public Harness()
        {
            Options.Incoming.DeliveryIdHeaders = [.. WebhookIncomingOptions.DefaultDeliveryIdHeaders];
            rejectLog = new IncomingRejectLogThrottle(Time);
        }

        public Task<IncomingWebhookResponse> Handle(Guid? guid = null, Dictionary<string, string>? headers = null, long? contentLength = -1, IPAddress? remote = null)
        {
            var registry = new WebhookComponentRegistry([new WebhookComponentDescriptor(WebhookComponentKind.IncomingProcessor, "test.processor", "Test", typeof(LogWebhookProcessor), null)]);
            var handler = new IncomingWebhookRequestHandler(
                new FakeCache(() => Webhook),
                RateLimiter,
                ClientLimiter,
                Store,
                InFlight,
                rejectLog,
                registry,
                Runner,
                new InlinePayloads(),
                Inbox,
                CallLog,
                new StaticOptionsMonitor(Options),
                new NullLogger(),
                Time);

            byte[] body = Encoding.UTF8.GetBytes(BODY);
            var request = new IncomingWebhookRequest
            {
                WebhookGuid = guid ?? Webhook.Guid,
                Url = "https://example.test/webhooks/in/x",
                Headers = headers ?? IncomingTestData.SignedHeaders(BODY),
                ContentLength = contentLength == -1 ? body.Length : contentLength,
                ContentType = "application/json",
                RemoteIpAddress = remote ?? IPAddress.Parse("203.0.113.5"),
                ReadBodyAsync = (max, token) =>
                {
                    BodyReads++;
                    return ReadBody?.Invoke(max, token) ?? Task.FromResult(body.Length > max ? null : body);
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

    private sealed class FakeClientLimiter : IIncomingClientRateLimiter
    {
        public bool Allow { get; set; } = true;

        public int Acquired { get; private set; }

        public int Released { get; private set; }

        public bool TryAcquire(IPAddress? address, int permitsPerMinute, out IncomingClientPermit permit, out TimeSpan? retryAfter)
        {
            permit = new IncomingClientPermit(IncomingClientRateLimiter.ClientKey(address), 1);
            retryAfter = Allow ? null : TimeSpan.FromSeconds(30);
            if (Allow)
            {
                Acquired++;
            }
            return Allow;
        }

        public void Release(IncomingClientPermit permit) => Released++;
    }

    private sealed class FakeStore : IIncomingWebhookStore
    {
        public const int CLAIM_ID = 501;

        public IncomingClaimResult ClaimResult { get; set; } = IncomingClaimResult.Claimed;

        public List<(int, string)> Claims { get; } = [];

        public List<(int, WebhookCallStatus)> FinishedClaims { get; } = [];

        public List<(int WebhookId, WebhookCallStatus Status)> LastCalls { get; } = [];

        public IncomingClaim TryClaim(IncomingWebhookDefinition webhook, string messageId, string? requestUrl, DateTime now, DateTime staleBefore)
        {
            Claims.Add((webhook.Id, messageId));
            return new IncomingClaim(ClaimResult, ClaimResult == IncomingClaimResult.Claimed ? CLAIM_ID : 0);
        }

        public void FinishClaim(int callLogId, WebhookCallStatus status) => FinishedClaims.Add((callLogId, status));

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

        public bool Fail { get; set; }

        public WebhookCallLogEntry Single => Entries.Single();

        public int Write(WebhookCallLogEntry entry)
        {
            Entries.Add(entry);
            return Fail ? 0 : Entries.Count;
        }
    }

    private sealed class NullLogger : IWebhooksEventLogger
    {
        public void LogInformation(string eventCode, string description) { }

        public void LogWarning(string eventCode, string description) { }

        public void LogError(string eventCode, string description) { }

        public void LogException(string eventCode, Exception exception, string? description = null) { }
    }

    private sealed class StaticOptionsMonitor(KenticoLabsWebhooksOptions value) : IOptionsMonitor<KenticoLabsWebhooksOptions>
    {
        public KenticoLabsWebhooksOptions CurrentValue => value;

        public KenticoLabsWebhooksOptions Get(string? name) => value;

        public IDisposable? OnChange(Action<KenticoLabsWebhooksOptions, string?> listener) => null;
    }
}

/// <summary>
/// UTC time that tests move forward; timers are the system's.
/// </summary>
internal sealed class ManualTimeProvider(DateTimeOffset now) : TimeProvider
{
    private DateTimeOffset now = now;

    public override DateTimeOffset GetUtcNow() => now;

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

    public void Advance(TimeSpan by) => now += by;
}
