using Kentico.Xperience.Labs.Webhooks.Admin;
using Kentico.Xperience.Labs.Webhooks.Admin.Components;
using Kentico.Xperience.Labs.Webhooks.Admin.Transport;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Labs.Webhooks.Tests;

public class KenticoLabsWebhooksOptionsTests
{
    private const string SECRET_ENCRYPTION_KEY = "KenticoLabsWebhooks:SecretEncryptionKey";
    private const string VALID_KEY = "options-test-key-0123456789-0123456789";

    [Test]
    public void Defaults_Are_Applied_Without_Configuration()
    {
        var options = Resolve([]);

        Assert.Multiple(() =>
        {
            Assert.That(options.Transport, Is.EqualTo(WebhookTransport.Auto));
            Assert.That(options.QueueNamePrefix, Is.EqualTo("kentico-labs-webhooks"));
            Assert.That(options.AllowInsecureTargets, Is.False);
            Assert.That(options.AllowedTargetHosts, Is.Empty);
            Assert.That(options.AllowedObjectTypes, Is.EqualTo(new[] { "om.contact", "om.contactgroupmember" }));
            Assert.That(options.MaxPendingDeliveriesPerWebhook, Is.EqualTo(10_000));
            Assert.That(options.Buffer.FlushInterval, Is.EqualTo(TimeSpan.FromSeconds(1)));
            Assert.That(options.Sender.DefaultTimeout, Is.EqualTo(TimeSpan.FromSeconds(10)));
            Assert.That(options.Sender.DefaultMaxAttempts, Is.EqualTo(8));
            Assert.That(options.Incoming.MaxPayloadBytes, Is.EqualTo(1024 * 1024));
            Assert.That(options.Incoming.LargeBodyThresholdBytes, Is.EqualTo(48 * 1024));
            Assert.That(options.CallLogRetentionDays, Is.EqualTo(30));
            Assert.That(options.ChangeHistoryRetentionDays, Is.EqualTo(365));
            Assert.That(options.EnvironmentName, Is.EqualTo("Testing"));
        });
    }

    [Test]
    public void Configuration_Section_Is_Bound_And_Replaces_Default_Lists()
    {
        var options = Resolve(new()
        {
            ["KenticoLabsWebhooks:Transport"] = "Database",
            ["KenticoLabsWebhooks:QueueNamePrefix"] = "acme-hooks",
            ["KenticoLabsWebhooks:AllowInsecureTargets"] = "true",
            ["KenticoLabsWebhooks:AllowedObjectTypes:0"] = "om.contact",
            ["KenticoLabsWebhooks:AllowedTargetHosts:0"] = "*.example.com",
            ["KenticoLabsWebhooks:Buffer:FlushInterval"] = "00:00:02",
            ["KenticoLabsWebhooks:Sender:DefaultMaxAttempts"] = "3",
            ["KenticoLabsWebhooks:Incoming:MaxPayloadBytes"] = "2048",
            ["KenticoLabsWebhooks:EnvironmentName"] = "QA",
        });

        Assert.Multiple(() =>
        {
            Assert.That(options.Transport, Is.EqualTo(WebhookTransport.Database));
            Assert.That(options.QueueNamePrefix, Is.EqualTo("acme-hooks"));
            Assert.That(options.AllowInsecureTargets, Is.True);
            Assert.That(options.AllowedObjectTypes, Is.EqualTo(new[] { "om.contact" }));
            Assert.That(options.AllowedTargetHosts, Is.EqualTo(new[] { "*.example.com" }));
            Assert.That(options.Buffer.FlushInterval, Is.EqualTo(TimeSpan.FromSeconds(2)));
            Assert.That(options.Sender.DefaultMaxAttempts, Is.EqualTo(3));
            Assert.That(options.Incoming.MaxPayloadBytes, Is.EqualTo(2048));
            Assert.That(options.EnvironmentName, Is.EqualTo("QA"));
        });
    }

    [Test]
    public void Callback_Runs_After_Configuration()
    {
        var options = Resolve(
            new() { ["KenticoLabsWebhooks:QueueNamePrefix"] = "from-config" },
            o => o.QueueNamePrefix = "from-callback");

        Assert.That(options.QueueNamePrefix, Is.EqualTo("from-callback"));
    }

    [TestCase("KenticoLabsWebhooks:QueueNamePrefix", "Bad_Prefix")]
    [TestCase("KenticoLabsWebhooks:QueueNamePrefix", "double--hyphen")]
    [TestCase("KenticoLabsWebhooks:QueueNamePrefix", "-leading")]
    [TestCase("KenticoLabsWebhooks:QueueNamePrefix", "a-prefix-that-is-much-longer-than-forty-chars")]
    [TestCase("KenticoLabsWebhooks:SecretEncryptionKey", "too-short")]
    [TestCase("KenticoLabsWebhooks:Buffer:FlushInterval", "00:00:00")]
    [TestCase("KenticoLabsWebhooks:Buffer:MaxBatchSize", "0")]
    [TestCase("KenticoLabsWebhooks:Sender:MaxConcurrentSends", "0")]
    [TestCase("KenticoLabsWebhooks:Sender:BackoffMax", "00:00:01")]
    [TestCase("KenticoLabsWebhooks:Incoming:MaxPayloadBytes", "-1")]
    [TestCase("KenticoLabsWebhooks:CallLogRetentionDays", "0")]
    [TestCase("KenticoLabsWebhooks:MaxPendingDeliveriesPerWebhook", "0")]
    [TestCase("KenticoLabsWebhooks:AllowedTargetHosts:0", "not a host")]
    public void Invalid_Values_Fail_Validation(string key, string value)
    {
        var exception = Assert.Throws<OptionsValidationException>(() => Resolve(new() { [key] = value }));

        Assert.That(exception!.Message, Does.Contain(key.Split(':')[^1] == "0" ? "AllowedTargetHosts" : key.Split(':')[^1]));
    }

    [Test]
    public void Valid_Secret_Encryption_Key_Passes()
    {
        var options = Resolve(new() { [SECRET_ENCRYPTION_KEY] = new string('k', 32) });

        Assert.That(options.SecretEncryptionKey, Has.Length.EqualTo(32));
    }

    [TestCase(null)]
    [TestCase("")]
    public void Missing_Secret_Encryption_Key_Fails_Validation(string? value)
    {
        var exception = Assert.Throws<OptionsValidationException>(() => Resolve(new() { [SECRET_ENCRYPTION_KEY] = value }));

        Assert.That(exception!.Message, Does.Contain("SecretEncryptionKey is required"));
    }

    [Test]
    public void Built_In_Components_Are_Registered()
    {
        using var provider = BuildProvider([]);
        var registry = provider.GetRequiredService<IWebhookComponentRegistry>();

        Assert.Multiple(() =>
        {
            Assert.That(registry.FindOutgoingTransformer("kentico.passthrough"), Is.Not.Null);
            Assert.That(registry.FindIncomingProcessor("kentico.log"), Is.Not.Null);
        });
    }

    [Test]
    public void Calling_Twice_Does_Not_Duplicate_Registrations()
    {
        var services = new ServiceCollection();
        services.AddKenticoLabsWebhooks();
        int count = services.Count;

        services.AddKenticoLabsWebhooks(o => o.AllowInsecureTargets = true);

        Assert.That(services, Has.Count.EqualTo(count + 1));
    }

    private static KenticoLabsWebhooksOptions Resolve(Dictionary<string, string?> settings, Action<KenticoLabsWebhooksOptions>? configure = null)
    {
        using var provider = BuildProvider(settings, configure);

        return provider.GetRequiredService<IOptions<KenticoLabsWebhooksOptions>>().Value;
    }

    private static ServiceProvider BuildProvider(Dictionary<string, string?> settings, Action<KenticoLabsWebhooksOptions>? configure = null)
    {
        // The key is required; tests that check it set it themselves.
        settings.TryAdd(SECRET_ENCRYPTION_KEY, VALID_KEY);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton<IHostEnvironment>(new TestHostEnvironment());
        services.AddKenticoLabsWebhooks(configure);

        return services.BuildServiceProvider();
    }

    private sealed class TestHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Testing";

        public string ApplicationName { get; set; } = "Tests";

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }
}
