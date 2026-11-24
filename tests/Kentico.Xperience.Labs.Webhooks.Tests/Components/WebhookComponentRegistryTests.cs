using Kentico.Xperience.Labs.Webhooks.Admin;
using Kentico.Xperience.Labs.Webhooks.Admin.Components;
using Kentico.Xperience.Labs.Webhooks.Admin.Incoming;
using Kentico.Xperience.Labs.Webhooks.Admin.Outgoing;

using Microsoft.Extensions.DependencyInjection;

namespace Kentico.Xperience.Labs.Webhooks.Tests.Components;

public class WebhookComponentRegistryTests
{
    [Test]
    public void Registered_Components_Are_Listed_With_Settings_Types()
    {
        using var provider = Build(b => b
            .AddIncomingProcessor<PlainProcessor>("acme.plain")
            .AddIncomingProcessor<SettingsProcessor>("acme.settings", "With settings")
            .AddOutgoingTransformer<SettingsTransformer>("acme.slack", "Slack"));
        var registry = provider.GetRequiredService<IWebhookComponentRegistry>();

        var plain = registry.FindIncomingProcessor("ACME.PLAIN");
        var withSettings = registry.FindIncomingProcessor("acme.settings");
        var transformer = registry.FindOutgoingTransformer("acme.slack");

        Assert.Multiple(() =>
        {
            Assert.That(plain, Is.Not.Null);
            Assert.That(plain!.DisplayName, Is.EqualTo("acme.plain"));
            Assert.That(plain.SettingsType, Is.Null);
            Assert.That(withSettings!.DisplayName, Is.EqualTo("With settings"));
            Assert.That(withSettings.SettingsType, Is.EqualTo(typeof(ProcessorSettings)));
            Assert.That(transformer!.SettingsType, Is.EqualTo(typeof(TransformerSettings)));
            Assert.That(registry.IncomingProcessors.Select(p => p.CodeName), Is.SupersetOf(new[] { "acme.plain", "acme.settings", "kentico.log" }));
            Assert.That(registry.FindOutgoingTransformer("acme.plain"), Is.Null);
        });
    }

    [Test]
    public void Duplicate_Code_Name_Is_Rejected()
    {
        var services = new ServiceCollection();
        var builder = services.AddKenticoLabsWebhooks().AddIncomingProcessor<PlainProcessor>("acme.dup");

        Assert.Multiple(() =>
        {
            Assert.That(() => builder.AddIncomingProcessor<SettingsProcessor>("ACME.DUP"), Throws.ArgumentException);
            Assert.That(() => builder.AddIncomingProcessor<PlainProcessor>("kentico.log"), Throws.ArgumentException);
            Assert.That(() => builder.AddOutgoingTransformer<SettingsTransformer>("acme.dup"), Throws.Nothing, "processors and transformers have separate code names");
        });
    }

    [Test]
    public void Duplicate_Descriptors_Registered_Directly_Are_Rejected()
    {
        var descriptor = new WebhookComponentDescriptor(WebhookComponentKind.IncomingProcessor, "x", "x", typeof(PlainProcessor), null);

        Assert.That(() => new WebhookComponentRegistry([descriptor, descriptor with { CodeName = "X" }]), Throws.InvalidOperationException);
    }

    [TestCase("")]
    [TestCase(" ")]
    [TestCase("has space")]
    [TestCase(".leading-dot")]
    [TestCase("slash/name")]
    public void Invalid_Code_Name_Is_Rejected(string codeName)
    {
        var builder = new ServiceCollection().AddKenticoLabsWebhooks();

        Assert.That(() => builder.AddIncomingProcessor<PlainProcessor>(codeName), Throws.ArgumentException);
    }

    [Test]
    public void Component_With_Two_Settings_Types_Is_Rejected() => Assert.That(
            () => WebhookComponentRegistry.CreateDescriptor(WebhookComponentKind.IncomingProcessor, typeof(TwoSettingsProcessor), "acme.two", null),
            Throws.ArgumentException);

    [Test]
    public async Task Created_Processor_Receives_Typed_Settings()
    {
        using var provider = Build(b => b.AddIncomingProcessor<SettingsProcessor>("acme.settings"));
        var registry = provider.GetRequiredService<IWebhookComponentRegistry>();
        using var scope = provider.CreateScope();

        var processor = registry.CreateIncomingProcessor("acme.settings", scope.ServiceProvider);
        var context = new IncomingWebhookContext(
            new WebhookReference(1, Guid.NewGuid(), "hook", "Hook"),
            "msg_1",
            DateTimeOffset.UtcNow,
            new Dictionary<string, string>(),
            "{}"u8.ToArray(),
            "application/json",
            """{"target":"crm"}""");

        var result = await processor.ProcessAsync(context, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result.Kind, Is.EqualTo(IncomingWebhookResultKind.Success));
            Assert.That(result.Body, Is.EqualTo("crm"));
        });
    }

    [Test]
    public void Unknown_Code_Name_Throws_On_Create()
    {
        using var provider = Build(_ => { });
        var registry = provider.GetRequiredService<IWebhookComponentRegistry>();

        Assert.That(() => registry.CreateOutgoingTransformer("missing", provider), Throws.TypeOf<KeyNotFoundException>());
    }

    private static ServiceProvider Build(Action<IKenticoLabsWebhooksBuilder> register)
    {
        var services = new ServiceCollection();
        register(services.AddKenticoLabsWebhooks());

        return services.BuildServiceProvider();
    }

    private sealed class PlainProcessor : IIncomingWebhookProcessor
    {
        public Task<IncomingWebhookResult> ProcessAsync(IncomingWebhookContext context, CancellationToken cancellationToken) =>
            Task.FromResult(IncomingWebhookResult.Success());
    }

    public sealed class ProcessorSettings
    {
        public string Target { get; set; } = "";
    }

    public sealed class TransformerSettings
    {
        public string Channel { get; set; } = "";
    }

    private sealed class SettingsProcessor : IIncomingWebhookProcessor<ProcessorSettings>
    {
        public Task<IncomingWebhookResult> ProcessAsync(IncomingWebhookContext<ProcessorSettings> context, CancellationToken cancellationToken) =>
            Task.FromResult(IncomingWebhookResult.Success(body: context.Settings.Target, contentType: "text/plain"));
    }

    private sealed class TwoSettingsProcessor : IIncomingWebhookProcessor<ProcessorSettings>, IIncomingWebhookProcessor<TransformerSettings>
    {
        public Task<IncomingWebhookResult> ProcessAsync(IncomingWebhookContext<ProcessorSettings> context, CancellationToken cancellationToken) =>
            Task.FromResult(IncomingWebhookResult.Success());

        public Task<IncomingWebhookResult> ProcessAsync(IncomingWebhookContext<TransformerSettings> context, CancellationToken cancellationToken) =>
            Task.FromResult(IncomingWebhookResult.Success());

        Task<IncomingWebhookResult> IIncomingWebhookProcessor.ProcessAsync(IncomingWebhookContext context, CancellationToken cancellationToken) =>
            Task.FromResult(IncomingWebhookResult.Success());
    }

    private sealed class SettingsTransformer : IOutgoingWebhookTransformer<TransformerSettings>
    {
        public Task<OutgoingWebhookRequest> TransformAsync(OutgoingWebhookContext<TransformerSettings> context, CancellationToken cancellationToken) =>
            Task.FromResult(OutgoingWebhookRequest.Json(context, new { text = context.Envelope.Type, channel = context.Settings.Channel }));
    }
}
