using System.Net;

using Kentico.Xperience.Labs.Webhooks.Admin.ChangeHistory;
using Kentico.Xperience.Labs.Webhooks.Admin.Data;
using Kentico.Xperience.Labs.Webhooks.Admin.Incoming;
using Kentico.Xperience.Labs.Webhooks.Admin.Outgoing;
using Kentico.Xperience.Labs.Webhooks.Admin.Security;
using Kentico.Xperience.Labs.Webhooks.Admin.UIPages.Shared;

namespace Kentico.Xperience.Labs.Webhooks.Tests.UIPages;

public class WebhookEventTypesTests
{
    [Test]
    public void ParseCustomNames_StripsPrefix_Lowercases_AndRemovesDuplicates() =>
        Assert.That(
            WebhookEventTypes.ParseCustomNames(" Order-Shipped, custom.invoice.paid;order-shipped\ncustom.\n"),
            Is.EqualTo(new[] { "order-shipped", "invoice.paid" }));

    [TestCase("order-shipped", true)]
    [TestCase("invoice.paid_v2", true)]
    [TestCase("-leading", false)]
    [TestCase("has space", false)]
    [TestCase("UPPER", false)]
    [TestCase("", false)]
    public void IsValidCustomName(string name, bool expected) =>
        Assert.That(WebhookEventTypes.IsValidCustomName(name), Is.EqualTo(expected));

    [Test]
    public void BuiltIn_ContainsTheD5EventTypes() => Assert.Multiple(() =>
                                                          {
                                                              Assert.That(WebhookEventTypes.IsBuiltIn("page.published"), Is.True);
                                                              Assert.That(WebhookEventTypes.IsBuiltIn("workflow.step_changed"), Is.True);
                                                              Assert.That(WebhookEventTypes.IsBuiltIn("custom.x"), Is.False);
                                                              Assert.That(WebhookEventTypes.BuiltIn, Has.Count.EqualTo(11));
                                                          });
}

public class WebhookCodeNameListTests
{
    [Test]
    public void Serialize_TrimsAndDeduplicates_EmptyGivesEmptyString() => Assert.Multiple(() =>
                                                                               {
                                                                                   Assert.That(WebhookCodeNameList.Serialize([" a ", "b", "A", "", null]), Is.EqualTo("[\"a\",\"b\"]"));
                                                                                   Assert.That(WebhookCodeNameList.Serialize([]), Is.Empty);
                                                                                   Assert.That(WebhookCodeNameList.Serialize(null), Is.Empty);
                                                                               });

    [TestCase(null)]
    [TestCase("")]
    [TestCase("not json")]
    public void Parse_InvalidOrEmpty_GivesEmptyList(string? json) =>
        Assert.That(WebhookCodeNameList.Parse(json), Is.Empty);

    [Test]
    public void Parse_RoundTrips() =>
        Assert.That(WebhookCodeNameList.Parse(WebhookCodeNameList.Serialize(["x.y", "z"])), Is.EqualTo(new[] { "x.y", "z" }));
}

public class IpAllowlistTests
{
    [Test]
    public void TryParse_AddressesAndRanges()
    {
        Assert.That(IpAllowlist.TryParse("203.0.113.0/24\r\n198.51.100.7, 2001:db8::/32", out var list, out string? error), Is.True, error);
        Assert.Multiple(() =>
        {
            Assert.That(list.Networks, Has.Count.EqualTo(3));
            Assert.That(list.Allows(IPAddress.Parse("203.0.113.9")), Is.True);
            Assert.That(list.Allows(IPAddress.Parse("::ffff:198.51.100.7")), Is.True);
            Assert.That(list.Allows(IPAddress.Parse("2001:db8::1")), Is.True);
            Assert.That(list.Allows(IPAddress.Parse("198.51.100.8")), Is.False);
        });
    }

    [Test]
    public void Empty_AllowsAll()
    {
        Assert.That(IpAllowlist.TryParse("  \n ", out var list, out _), Is.True);
        Assert.That(list.Allows(IPAddress.Loopback), Is.True);
    }

    [TestCase("999.1.1.1", "'999.1.1.1' is not a valid IP address or CIDR range.")]
    [TestCase("10.0.0.0/40", "'10.0.0.0/40' is not a valid CIDR range (for example 203.0.113.0/24).")]
    public void TryParse_Invalid_ReportsEntry(string text, string expected)
    {
        Assert.That(IpAllowlist.TryParse(text, out _, out string? error), Is.False);
        Assert.That(error, Is.EqualTo(expected));
    }
}

public class WebhookSecretRotationTests
{
    private static readonly DateTime now = new(2026, 11, 24, 12, 0, 0, DateTimeKind.Local);

    [Test]
    public void Rotate_KeepsOldValueAsPrevious_ForTheWindow()
    {
        var rotation = WebhookSecretRotation.Rotate("old", "new", now, TimeSpan.FromHours(24));

        Assert.That(rotation, Is.EqualTo(new WebhookSecretRotation("new", "old", now.AddHours(24))));
    }

    [Test]
    public void Rotate_WithoutCurrentOrWindow_HasNoPrevious() => Assert.Multiple(() =>
                                                                      {
                                                                          Assert.That(WebhookSecretRotation.Rotate("", "new", now, TimeSpan.FromHours(1)), Is.EqualTo(new WebhookSecretRotation("new", "", null)));
                                                                          Assert.That(WebhookSecretRotation.Rotate("old", "new", now, TimeSpan.Zero), Is.EqualTo(new WebhookSecretRotation("new", "", null)));
                                                                      });

    [TestCase("whsec_abcdef", "cdef")]
    [TestCase("abc", "abc")]
    [TestCase("", "")]
    public void Hint_IsTheLastFourCharacters(string secret, string expected) =>
        Assert.That(WebhookSecretManager.Hint(secret), Is.EqualTo(expected));
}

public class WebhookAdminFormattingTests
{
    [TestCase(true, "Development", "Development", true)]
    [TestCase(true, "", "Development", false)]
    [TestCase(true, "Production", "Development", false)]
    [TestCase(false, "Development", "Development", false)]
    public void IsEnabledHere_FollowsD10(bool enabled, string environment, string current, bool expected) =>
        Assert.That(WebhookListingCells.IsEnabledHere(enabled, environment, current), Is.EqualTo(expected));

    [Test]
    public void Enabled_DescribesOtherEnvironments() => Assert.Multiple(() =>
                                                             {
                                                                 Assert.That(WebhookListingCells.Enabled(true, "Development", "Development"), Is.EqualTo("Yes"));
                                                                 Assert.That(WebhookListingCells.Enabled(true, "QA", "Development"), Is.EqualTo("No (enabled in QA)"));
                                                                 Assert.That(WebhookListingCells.Enabled(false, "", "Development"), Is.EqualTo("No"));
                                                             });

    [TestCase("https://example.com/hooks", "example.com")]
    [TestCase("http://localhost:54860/hooks/x", "localhost:54860")]
    [TestCase("not a url", "not a url")]
    public void TargetHost(string url, string expected) =>
        Assert.That(WebhookListingCells.TargetHost(url), Is.EqualTo(expected));

    [TestCase("OutgoingWebhookTargetUrl", "Target URL")]
    [TestCase("IncomingWebhookIpAllowlist", "IP allowlist")]
    [TestCase("IncomingWebhookSettingsJson", "Settings")]
    [TestCase("IncomingWebhookApiKeyHeaderName", "API key header name")]
    public void FieldName(string column, string expected) =>
        Assert.That(WebhookChangeHistoryListingPage.FieldName(column, column.StartsWith("Incoming", StringComparison.Ordinal) ? "IncomingWebhook" : "OutgoingWebhook"), Is.EqualTo(expected));

    [Test]
    public void FormatChanges_CollapsesSecretColumns_AndShowsFieldChanges()
    {
        string json = WebhookChangeDiffBuilder.ToJson(
        [
            new WebhookFieldChange("OutgoingWebhookSigningSecret", "(set)", "(set)", true),
            new WebhookFieldChange("OutgoingWebhookSigningSecretHint", "(set)", "(set)", true),
            new WebhookFieldChange("OutgoingWebhookName", "Old", "New"),
            new WebhookFieldChange("OutgoingWebhookDescription", null, "Added"),
        ]);

        Assert.That(
            WebhookChangeHistoryListingPage.FormatChanges(json, "OutgoingWebhook"),
            Is.EqualTo("Signing secret: changed; Name: Old → New; Description: Added"));
    }

    [Test]
    public void EndpointPath_UsesTheWebhookGuid()
    {
        var guid = Guid.Parse("3f2c1d0e-1111-2222-3333-444455556666");
        Assert.That(IncomingWebhookEndpoint.GetUrl("https://site.test/", guid), Is.EqualTo("https://site.test/webhooks/in/3f2c1d0e-1111-2222-3333-444455556666"));
    }
}
