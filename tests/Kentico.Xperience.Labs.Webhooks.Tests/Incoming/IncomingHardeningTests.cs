using System.Net;

using Kentico.Xperience.Labs.Webhooks.Admin;
using Kentico.Xperience.Labs.Webhooks.Admin.Components;
using Kentico.Xperience.Labs.Webhooks.Admin.Data;
using Kentico.Xperience.Labs.Webhooks.Admin.Incoming;
using Kentico.Xperience.Labs.Webhooks.Admin.Incoming.Pipeline;
using Kentico.Xperience.Labs.Webhooks.Admin.Logging;
using Kentico.Xperience.Labs.Webhooks.Admin.Security;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Labs.Webhooks.Tests.Incoming;

public class IncomingHeaderCheckTests
{
    private static readonly TimeSpan tolerance = TimeSpan.FromMinutes(5);

    private static IncomingAuthResult Check(IncomingWebhookDefinition webhook, Dictionary<string, string> headers) =>
        IncomingWebhookChecks.CheckHeaders(webhook, headers, IncomingTestData.Now, IncomingTestData.Now.UtcDateTime, tolerance);

    [Test]
    public void Signed_Headers_Pass_Without_The_Body() =>
        Assert.That(Check(IncomingTestData.Webhook(), IncomingTestData.SignedHeaders("other body")).Succeeded, Is.True);

    [TestCase("webhook-id")]
    [TestCase("webhook-timestamp")]
    [TestCase("webhook-signature")]
    public void Missing_Header_Fails(string header)
    {
        var headers = IncomingTestData.SignedHeaders("{}");
        headers.Remove(header);

        Assert.That(Check(IncomingTestData.Webhook(), headers).Error, Does.Contain("is missing"));
    }

    [TestCase(-6, "older than")]
    [TestCase(6, "in the future")]
    public void Timestamp_Outside_Window_Fails(int minutes, string error) =>
        Assert.That(Check(IncomingTestData.Webhook(), IncomingTestData.SignedHeaders("{}", timestamp: IncomingTestData.Now.AddMinutes(minutes))).Error, Does.Contain(error));

    [Test]
    public void Non_Numeric_Timestamp_Fails()
    {
        var headers = IncomingTestData.SignedHeaders("{}");
        headers["webhook-timestamp"] = "yesterday";

        Assert.That(Check(IncomingTestData.Webhook(), headers).Error, Does.Contain("not a Unix timestamp"));
    }

    [Test]
    public void No_Signing_Secret_Fails() =>
        Assert.That(Check(IncomingTestData.Webhook(w => w with { SigningSecret = null }), IncomingTestData.SignedHeaders("{}")).Error, Does.Contain("no signing secret"));

    [Test]
    public void Api_Key_Is_Fully_Checked()
    {
        string key = ApiKeyHasher.GenerateKey();
        var webhook = IncomingTestData.Webhook(w => w with { AuthType = WebhookAuthType.ApiKey, ApiKeyHash = ApiKeyHasher.Hash(key) });

        Assert.Multiple(() =>
        {
            Assert.That(Check(webhook, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["X-Api-Key"] = key }).Succeeded, Is.True);
            Assert.That(Check(webhook, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["X-Api-Key"] = "whk_wrong" }).Succeeded, Is.False);
        });
    }
}

public class IncomingClientRateLimiterTests
{
    [Test]
    public void Limits_Each_Client_Per_Minute()
    {
        var time = new ManualTimeProvider(IncomingTestData.Now);
        var limiter = new IncomingClientRateLimiter(time);
        var a = IPAddress.Parse("203.0.113.1");
        var b = IPAddress.Parse("203.0.113.2");

        bool[] results = [.. Enumerable.Range(0, 3).Select(i => limiter.TryAcquire(a, 2, out _, out _))];
        bool other = limiter.TryAcquire(b, 2, out _, out _);
        limiter.TryAcquire(a, 2, out _, out var retryAfter);
        time.Advance(TimeSpan.FromMinutes(1));
        bool nextMinute = limiter.TryAcquire(a, 2, out _, out _);

        Assert.Multiple(() =>
        {
            Assert.That(results, Is.EqualTo(new[] { true, true, false }));
            Assert.That(other, Is.True);
            Assert.That(retryAfter, Is.GreaterThan(TimeSpan.Zero).And.LessThanOrEqualTo(TimeSpan.FromMinutes(1)));
            Assert.That(nextMinute, Is.True);
        });
    }

    [Test]
    public void Released_Permits_Do_Not_Count()
    {
        var limiter = new IncomingClientRateLimiter(new ManualTimeProvider(IncomingTestData.Now));
        var address = IPAddress.Parse("203.0.113.1");

        for (int i = 0; i < 5; i++)
        {
            Assert.That(limiter.TryAcquire(address, 2, out var permit, out _), Is.True);
            limiter.Release(permit);
        }
    }

    [Test]
    public void Release_From_An_Earlier_Window_Is_Ignored()
    {
        var time = new ManualTimeProvider(IncomingTestData.Now);
        var limiter = new IncomingClientRateLimiter(time);
        var address = IPAddress.Parse("203.0.113.1");

        limiter.TryAcquire(address, 1, out var old, out _);
        time.Advance(TimeSpan.FromMinutes(1));
        limiter.TryAcquire(address, 1, out _, out _);
        limiter.Release(old);

        Assert.That(limiter.TryAcquire(address, 1, out _, out _), Is.False);
    }

    [Test]
    public void Ipv6_Clients_Share_Their_64_Prefix() => Assert.Multiple(() =>
                                                             {
                                                                 Assert.That(IncomingClientRateLimiter.ClientKey(IPAddress.Parse("2001:db8:1:2::1")), Is.EqualTo(IncomingClientRateLimiter.ClientKey(IPAddress.Parse("2001:db8:1:2:ffff::9"))));
                                                                 Assert.That(IncomingClientRateLimiter.ClientKey(IPAddress.Parse("2001:db8:1:2::1")), Is.Not.EqualTo(IncomingClientRateLimiter.ClientKey(IPAddress.Parse("2001:db8:1:3::1"))));
                                                                 Assert.That(IncomingClientRateLimiter.ClientKey(IPAddress.Parse("::ffff:203.0.113.1")), Is.EqualTo("203.0.113.1"));
                                                                 Assert.That(IncomingClientRateLimiter.ClientKey(null), Is.EqualTo("-"));
                                                             });
}

public class IncomingRejectLogThrottleTests
{
    [Test]
    public void One_Row_Per_Webhook_Reason_And_Interval()
    {
        var time = new ManualTimeProvider(IncomingTestData.Now);
        var throttle = new IncomingRejectLogThrottle(time);

        bool first = throttle.ShouldLog(1, "401", out int s1);
        bool second = throttle.ShouldLog(1, "401", out _);
        bool third = throttle.ShouldLog(1, "401", out _);
        bool otherReason = throttle.ShouldLog(1, "403", out _);
        bool otherWebhook = throttle.ShouldLog(2, "401", out _);
        time.Advance(IncomingRejectLogThrottle.Interval);
        bool later = throttle.ShouldLog(1, "401", out int s2);

        Assert.Multiple(() =>
        {
            Assert.That((first, s1), Is.EqualTo((true, 0)));
            Assert.That(second || third, Is.False);
            Assert.That(otherReason && otherWebhook, Is.True);
            Assert.That((later, s2), Is.EqualTo((true, 2)));
        });
    }
}

public class IncomingProcessorRunnerTests
{
    [Test]
    public async Task Timed_Out_Processor_Keeps_Its_Scope_Until_It_Ends()
    {
        var gate = new TaskCompletionSource();
        var services = new ServiceCollection();
        services.AddScoped<ScopedDependency>();
        services.AddScoped(sp => new StubbornProcessor(sp.GetRequiredService<ScopedDependency>(), gate.Task));
        await using var provider = services.BuildServiceProvider();
        var runner = CreateRunner(provider, typeof(StubbornProcessor), TimeSpan.FromMilliseconds(50));

        var outcome = await runner.RunAsync(Webhook(), Context(), CancellationToken.None);
        var dependency = StubbornProcessor.LastDependency!;
        bool disposedWhileRunning = dependency.Disposed;
        gate.SetResult();
        await outcome.StillRunning!.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Kind, Is.EqualTo(IncomingProcessingOutcomeKind.TimedOut));
            Assert.That(disposedWhileRunning, Is.False);
            Assert.That(dependency.Disposed, Is.True);
        });
    }

    [Test]
    public async Task Finished_Processor_Disposes_Its_Scope_At_Once()
    {
        var services = new ServiceCollection();
        services.AddScoped<ScopedDependency>();
        services.AddScoped(sp => new StubbornProcessor(sp.GetRequiredService<ScopedDependency>(), Task.CompletedTask));
        await using var provider = services.BuildServiceProvider();
        var runner = CreateRunner(provider, typeof(StubbornProcessor), TimeSpan.FromSeconds(5));

        var outcome = await runner.RunAsync(Webhook(), Context(), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Kind, Is.EqualTo(IncomingProcessingOutcomeKind.Success));
            Assert.That(outcome.StillRunning, Is.Null);
            Assert.That(StubbornProcessor.LastDependency!.Disposed, Is.True);
        });
    }

    [Test]
    public async Task Cancelled_Call_With_A_Running_Processor_Throws_With_The_Running_Task()
    {
        var gate = new TaskCompletionSource();
        var services = new ServiceCollection();
        services.AddScoped<ScopedDependency>();
        services.AddScoped(sp => new StubbornProcessor(sp.GetRequiredService<ScopedDependency>(), gate.Task));
        await using var provider = services.BuildServiceProvider();
        var runner = CreateRunner(provider, typeof(StubbornProcessor), TimeSpan.FromSeconds(30));
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        var ex = await Assert.ThrowsAsync<IncomingProcessorAbortedException>(() => runner.RunAsync(Webhook(), Context(), cancel.Token));
        bool disposedWhileRunning = StubbornProcessor.LastDependency!.Disposed;
        gate.SetResult();
        await ex!.StillRunning.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Multiple(() =>
        {
            Assert.That(disposedWhileRunning, Is.False);
            Assert.That(StubbornProcessor.LastDependency.Disposed, Is.True);
        });
    }

    private static IncomingWebhookProcessorRunner CreateRunner(ServiceProvider provider, Type processorType, TimeSpan timeout)
    {
        var options = new KenticoLabsWebhooksOptions();
        options.Incoming.ProcessorTimeout = timeout;
        var registry = new WebhookComponentRegistry([new WebhookComponentDescriptor(WebhookComponentKind.IncomingProcessor, "test.processor", "Test", processorType, null)]);

        return new IncomingWebhookProcessorRunner(provider.GetRequiredService<IServiceScopeFactory>(), registry, new StaticOptions(options), new NullLogger());
    }

    private static IncomingWebhookDefinition Webhook() => IncomingTestData.Webhook();

    private static IncomingWebhookContext Context() =>
        new(Webhook().Reference, "msg_1", IncomingTestData.Now, new Dictionary<string, string>(), Array.Empty<byte>(), "application/json", null, isQueued: false, attemptNumber: 1);

    private sealed class ScopedDependency : IDisposable
    {
        public bool Disposed { get; private set; }

        public void Dispose() => Disposed = true;
    }

    // Ignores its cancellation token.
    private sealed class StubbornProcessor(ScopedDependency dependency, Task gate) : IIncomingWebhookProcessor
    {
        public static ScopedDependency? LastDependency { get; private set; }

        public async Task<IncomingWebhookResult> ProcessAsync(IncomingWebhookContext context, CancellationToken cancellationToken)
        {
            LastDependency = dependency;
            await gate;
            return IncomingWebhookResult.Success();
        }
    }

    private sealed class StaticOptions(KenticoLabsWebhooksOptions value) : IOptionsMonitor<KenticoLabsWebhooksOptions>
    {
        public KenticoLabsWebhooksOptions CurrentValue => value;

        public KenticoLabsWebhooksOptions Get(string? name) => value;

        public IDisposable? OnChange(Action<KenticoLabsWebhooksOptions, string?> listener) => null;
    }

    private sealed class NullLogger : IWebhooksEventLogger
    {
        public void LogInformation(string eventCode, string description) { }

        public void LogWarning(string eventCode, string description) { }

        public void LogError(string eventCode, string description) { }

        public void LogException(string eventCode, Exception exception, string? description = null) { }
    }
}

public class IncomingClaimSqlTests
{
    [Test]
    public void Claim_Index_Is_Unique_And_Filtered()
    {
        var index = WebhooksModuleInstaller.Indexes.Single(i => i.Name == WebhooksModuleInstaller.INCOMING_CLAIM_INDEX);

        string sql = WebhooksModuleInstaller.BuildCreateIndexSql(index);

        Assert.Multiple(() =>
        {
            Assert.That(sql, Does.Contain("CREATE UNIQUE NONCLUSTERED INDEX [IX_KenticoLabsWebhooks_CallLog_Incoming_Claim] ON [KenticoLabsWebhooks_CallLog] ([CallLogWebhookID], [CallLogMessageID]) WHERE "));
            Assert.That(sql, Does.Contain("[CallLogStatus] IN (N'Processing', N'Succeeded')"));
            Assert.That(sql, Does.Contain($"[CallLogRequestMethod] = N'{IncomingWebhookStore.CLAIM_METHOD}'"));
            Assert.That(sql, Does.Contain("NOT EXISTS (SELECT 1 FROM sys.indexes"));
        });
    }

    [Test]
    public void Indexes_Without_A_Filter_Are_Unchanged()
    {
        string sql = WebhooksModuleInstaller.BuildCreateIndexSql(WebhooksModuleInstaller.Indexes[0]);

        Assert.That(sql.TrimEnd(), Does.EndWith("([IncomingWebhookCodeName]);"));
    }

    [Test]
    public void Claim_Sql_Uses_The_Index_Filter_Values() => Assert.Multiple(() =>
                                                                 {
                                                                     Assert.That(IncomingWebhookStore.CLAIM_SQL, Does.Contain("ERROR_NUMBER() NOT IN (2601, 2627) THROW"));
                                                                     Assert.That(IncomingWebhookStore.CLAIM_SQL, Does.Contain("[CallLogStatus] = @Processing AND [CallLogCreatedWhen] < @StaleBefore"));
                                                                     Assert.That(nameof(WebhookCallStatus.Processing), Has.Length.LessThanOrEqualTo(20));
                                                                 });

    [Test]
    public void Options_Validate_The_New_Incoming_Limits()
    {
        var value = new KenticoLabsWebhooksOptions();
        value.Incoming.UnauthenticatedRateLimitPerMinute = -1;
        value.Incoming.BodyReadTimeout = TimeSpan.Zero;

        string? failure = new KenticoLabsWebhooksOptionsValidator().Validate(null, value).FailureMessage;

        Assert.Multiple(() =>
        {
            Assert.That(failure, Does.Contain("UnauthenticatedRateLimitPerMinute must not be negative"));
            Assert.That(failure, Does.Contain("BodyReadTimeout"));
            Assert.That(new WebhookIncomingOptions().UnauthenticatedRateLimitPerMinute, Is.EqualTo(120));
        });
    }
}
