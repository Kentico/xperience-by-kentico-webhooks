using CMS.DataEngine;
using CMS.Membership;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Labs.Webhooks.Admin.Data;
using Kentico.Xperience.Labs.Webhooks.Admin.Operations;
using Kentico.Xperience.Labs.Webhooks.Admin.Outgoing.Delivery;
using Kentico.Xperience.Labs.Webhooks.Admin.UIPages;
using Kentico.Xperience.Labs.Webhooks.Admin.UIPages.Incoming;
using Kentico.Xperience.Labs.Webhooks.Admin.UIPages.Shared;
using Kentico.Xperience.Labs.Webhooks.Admin.UIPages.TestConsole;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

[assembly: UIPage(
    parentType: typeof(WebhooksApplicationPage),
    slug: WebhookTestConsolePage.SLUG,
    uiPageType: typeof(WebhookTestConsolePage),
    name: "Test console",
    templateName: WebhookTestConsolePage.TEMPLATE_NAME,
    order: WebhooksNavigationOrder.TEST_CONSOLE,
    Icon = Icons.PaperPlane)]

namespace Kentico.Xperience.Labs.Webhooks.Admin.UIPages.TestConsole;

/// <summary>
/// Test console: sends a ping or sample event to an outgoing webhook's target and shows the result; flushes the
/// in-memory buffer on every instance; shows what an incoming webhook expects (endpoint, signature, curl command).
/// Sending and flushing need Update; signing with the stored secret needs Manage secrets.
/// </summary>
[UIEvaluatePermission(SystemPermissions.VIEW)]
internal sealed class WebhookTestConsolePage(
    IInfoProvider<OutgoingWebhookInfo> outgoingProvider,
    IInfoProvider<IncomingWebhookInfo> incomingProvider,
    WebhookTestConsoleService console,
    IWebhookControlSignals signals,
    WebhookAdminLinks links,
    IHttpContextAccessor httpContextAccessor,
    IUIPermissionEvaluator permissionEvaluator,
    IOptions<KenticoLabsWebhooksOptions> options) : Page<WebhookTestConsoleClientProperties>
{
    public const string SLUG = "test-console";

    public const string TEMPLATE_NAME = "@kentico/xperience-labs-webhooks-admin/TestConsole";

    public override async Task<WebhookTestConsoleClientProperties> ConfigureTemplateProperties(WebhookTestConsoleClientProperties properties)
    {
        links.Remember(httpContextAccessor.HttpContext);
        string environment = options.Value.EnvironmentName ?? string.Empty;

        properties.OutgoingWebhooks = [.. (await outgoingProvider.Get()
                .Columns(nameof(OutgoingWebhookInfo.OutgoingWebhookID), nameof(OutgoingWebhookInfo.OutgoingWebhookName), nameof(OutgoingWebhookInfo.OutgoingWebhookTargetUrl),
                    nameof(OutgoingWebhookInfo.OutgoingWebhookEnabled), nameof(OutgoingWebhookInfo.OutgoingWebhookEnabledEnvironment), nameof(OutgoingWebhookInfo.OutgoingWebhookStatus))
                .OrderBy(nameof(OutgoingWebhookInfo.OutgoingWebhookName))
                .GetEnumerableTypedResultAsync())
            .Select(w => new TestConsoleOutgoingWebhook(
                w.OutgoingWebhookID,
                w.OutgoingWebhookName,
                WebhookListingCells.TargetHost(w.OutgoingWebhookTargetUrl),
                WebhookListingCells.IsEnabledHere(w.OutgoingWebhookEnabled, w.OutgoingWebhookEnabledEnvironment, environment),
                string.Equals(w.OutgoingWebhookStatus, nameof(OutgoingWebhookState.Blocked), StringComparison.OrdinalIgnoreCase)))];
        properties.IncomingWebhooks = [.. (await incomingProvider.Get()
                .Columns(nameof(IncomingWebhookInfo.IncomingWebhookID), nameof(IncomingWebhookInfo.IncomingWebhookName), nameof(IncomingWebhookInfo.IncomingWebhookAuthType))
                .OrderBy(nameof(IncomingWebhookInfo.IncomingWebhookName))
                .GetEnumerableTypedResultAsync())
            .Select(w => new TestConsoleIncomingWebhook(
                w.IncomingWebhookID,
                w.IncomingWebhookName,
                w.IncomingWebhookAuthType == nameof(WebhookAuthType.ApiKey) ? "API key" : "Signature"))];
        properties.EventTypes = [.. WebhookSampleEvents.Types.Select(t => new TestConsoleOption(t.Type, t.DisplayName))];
        properties.CanSend = (await permissionEvaluator.Evaluate(SystemPermissions.UPDATE)).Succeeded;
        properties.CanUseStoredSecret = (await permissionEvaluator.Evaluate(WebhooksPermissions.MANAGE_SECRETS)).Succeeded;

        return properties;
    }

    /// <summary>
    /// Sends a ping or sample event to an outgoing webhook's target now and returns the response.
    /// </summary>
    [PageCommand(CommandName = "SEND", Permission = SystemPermissions.UPDATE)]
    public async Task<ICommandResponse<WebhookTestSendResult?>> Send(TestConsoleSendArguments arguments, CancellationToken cancellationToken)
    {
        var result = await console.SendAsync(arguments?.WebhookId ?? 0, arguments?.EventType ?? WebhookSampleEvents.PING, cancellationToken);
        if (result is null)
        {
            return ResponseFrom<WebhookTestSendResult?>(null).AddErrorMessage("The webhook no longer exists.");
        }

        // The result panel shows the outcome; no toast.
        return ResponseFrom<WebhookTestSendResult?>(result);
    }

    /// <summary>
    /// Writes buffered deliveries to the database now, on every instance.
    /// </summary>
    [PageCommand(CommandName = "FLUSH", Permission = SystemPermissions.UPDATE)]
    public Task<ICommandResponse> Flush()
    {
        signals.FlushNow();
        return Task.FromResult(Response().AddSuccessMessage("The delivery buffer was flushed on every instance."));
    }

    /// <summary>
    /// Endpoint, signed content, signature, and curl command for an incoming webhook.
    /// </summary>
    [PageCommand(CommandName = "PREVIEW", Permission = SystemPermissions.VIEW)]
    public async Task<ICommandResponse<WebhookSignaturePreview?>> Preview(TestConsolePreviewArguments arguments, CancellationToken cancellationToken)
    {
        arguments ??= new TestConsolePreviewArguments();
        if (arguments.UseStoredSecret && !(await permissionEvaluator.Evaluate(WebhooksPermissions.MANAGE_SECRETS)).Succeeded)
        {
            return ResponseFrom<WebhookSignaturePreview?>(null).AddErrorMessage("Signing with the stored secret needs the 'Manage secrets' permission.");
        }

        var webhook = await incomingProvider.GetAsync(arguments.WebhookId, cancellationToken);
        if (webhook is null)
        {
            return ResponseFrom<WebhookSignaturePreview?>(null).AddErrorMessage("The webhook no longer exists.");
        }

        string endpoint = IncomingWebhookGeneral.EndpointUrl(httpContextAccessor.HttpContext, webhook.IncomingWebhookGUID);
        var preview = console.Preview(webhook.IncomingWebhookID, endpoint, arguments.Body, arguments.Timestamp, arguments.Secret, arguments.UseStoredSecret);

        return ResponseFrom(preview);
    }
}

/// <summary>Client properties of the test console template.</summary>
internal sealed class WebhookTestConsoleClientProperties : TemplateClientProperties
{
    public IReadOnlyList<TestConsoleOutgoingWebhook> OutgoingWebhooks { get; set; } = [];

    public IReadOnlyList<TestConsoleIncomingWebhook> IncomingWebhooks { get; set; } = [];

    public IReadOnlyList<TestConsoleOption> EventTypes { get; set; } = [];

    /// <summary>Update permission: send and flush.</summary>
    public bool CanSend { get; set; }

    /// <summary>Manage secrets permission: sign previews with the stored secret.</summary>
    public bool CanUseStoredSecret { get; set; }

}

internal sealed record TestConsoleOutgoingWebhook(int Id, string Name, string TargetHost, bool EnabledHere, bool Blocked);

internal sealed record TestConsoleIncomingWebhook(int Id, string Name, string AuthType);

internal sealed record TestConsoleOption(string Value, string Label);

internal sealed class TestConsoleSendArguments
{
    public int WebhookId { get; set; }

    public string? EventType { get; set; }
}

internal sealed class TestConsolePreviewArguments
{
    public int WebhookId { get; set; }

    public string? Body { get; set; }

    /// <summary>Unix seconds; empty for now.</summary>
    public long? Timestamp { get; set; }

    /// <summary>Signing secret typed by the user (used once, never stored or logged).</summary>
    public string? Secret { get; set; }

    public bool UseStoredSecret { get; set; }
}
