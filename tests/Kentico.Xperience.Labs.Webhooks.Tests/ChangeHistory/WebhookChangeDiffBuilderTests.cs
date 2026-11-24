using Kentico.Xperience.Labs.Webhooks.Admin.ChangeHistory;
using Kentico.Xperience.Labs.Webhooks.Admin.Data;

namespace Kentico.Xperience.Labs.Webhooks.Tests.ChangeHistory;

public class WebhookChangeDiffBuilderTests
{
    private static readonly string[] secrets = ["SigningSecret", "ApiKeyHash"];
    private static readonly string[] ignored = ["ID", "LastCallWhen"];

    [Test]
    public void Changed_Fields_Have_Before_And_After()
    {
        var changes = Build(
            new() { ["Name"] = "Old", ["Enabled"] = true, ["Limit"] = 10 },
            new() { ["Name"] = "New", ["Enabled"] = true, ["Limit"] = 20 });

        Assert.That(changes, Is.EqualTo(new[]
        {
            new WebhookFieldChange("Limit", "10", "20"),
            new WebhookFieldChange("Name", "Old", "New"),
        }));
    }

    [Test]
    public void Secret_Values_Are_Masked()
    {
        var changes = Build(
            new() { ["SigningSecret"] = "v1:old-cipher", ["ApiKeyHash"] = null },
            new() { ["SigningSecret"] = "v1:new-cipher", ["ApiKeyHash"] = "sha256:abc" });

        string json = WebhookChangeDiffBuilder.ToJson(changes);

        Assert.Multiple(() =>
        {
            Assert.That(changes, Is.EqualTo(new[]
            {
                new WebhookFieldChange("ApiKeyHash", null, WebhookChangeDiffBuilder.SECRET_SET, true),
                new WebhookFieldChange("SigningSecret", WebhookChangeDiffBuilder.SECRET_SET, WebhookChangeDiffBuilder.SECRET_SET, true),
            }));
            Assert.That(json, Does.Not.Contain("cipher").And.Not.Contain("sha256"));
        });
    }

    [Test]
    public void Ignored_And_Unchanged_Fields_Are_Left_Out()
    {
        var changes = Build(
            new() { ["ID"] = 1, ["LastCallWhen"] = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), ["Name"] = "Same", ["Empty"] = DBNull.Value },
            new() { ["ID"] = 2, ["LastCallWhen"] = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc), ["Name"] = "Same", ["Empty"] = "" });

        Assert.That(changes, Is.Empty);
    }

    [Test]
    public void Insert_Lists_Non_Empty_Fields()
    {
        var changes = Build([], new() { ["Name"] = "Hook", ["Description"] = "", ["SigningSecret"] = "v1:x" });

        Assert.That(changes, Is.EqualTo(new[]
        {
            new WebhookFieldChange("Name", null, "Hook"),
            new WebhookFieldChange("SigningSecret", null, WebhookChangeDiffBuilder.SECRET_SET, true),
        }));
    }

    [Test]
    public void Values_Are_Formatted_Invariantly()
    {
        var changes = Build(
            new() { ["When"] = new DateTime(2026, 11, 24, 10, 0, 0, DateTimeKind.Utc), ["Rate"] = 1.5 },
            new() { ["When"] = new DateTime(2026, 11, 24, 11, 0, 0, DateTimeKind.Utc), ["Rate"] = 2.5 });

        Assert.Multiple(() =>
        {
            Assert.That(changes[0], Is.EqualTo(new WebhookFieldChange("Rate", "1.5", "2.5")));
            Assert.That(changes[1].After, Is.EqualTo("2026-11-24T11:00:00.0000000Z"));
        });
    }

    [Test]
    public void Action_Is_Secret_Rotated_When_A_Secret_Changed()
    {
        var changes = Build(new() { ["SigningSecret"] = "a", ["Enabled"] = false }, new() { ["SigningSecret"] = "b", ["Enabled"] = true });

        Assert.That(WebhookChangeDiffBuilder.ResolveUpdateAction(changes, "Enabled"), Is.EqualTo(WebhookChangeAction.SecretRotated));
    }

    [TestCase(false, true, WebhookChangeAction.Enabled)]
    [TestCase(true, false, WebhookChangeAction.Disabled)]
    public void Action_Follows_Enabled_Column(bool before, bool after, WebhookChangeAction expected)
    {
        var changes = Build(new() { ["Enabled"] = before, ["Name"] = "a" }, new() { ["Enabled"] = after, ["Name"] = "b" });

        Assert.That(WebhookChangeDiffBuilder.ResolveUpdateAction(changes, "Enabled"), Is.EqualTo(expected));
    }

    [Test]
    public void Action_Is_Updated_Or_None()
    {
        var updated = Build(new() { ["Name"] = "a" }, new() { ["Name"] = "b" });
        var none = Build(new() { ["LastCallWhen"] = DateTime.MinValue }, new() { ["LastCallWhen"] = DateTime.MaxValue });

        Assert.Multiple(() =>
        {
            Assert.That(WebhookChangeDiffBuilder.ResolveUpdateAction(updated, "Enabled"), Is.EqualTo(WebhookChangeAction.Updated));
            Assert.That(WebhookChangeDiffBuilder.ResolveUpdateAction(none, "Enabled"), Is.Null);
        });
    }

    [Test]
    public void Json_Round_Trips()
    {
        var changes = Build(new() { ["Name"] = "a", ["SigningSecret"] = null }, new() { ["Name"] = "b", ["SigningSecret"] = "x" });

        string json = WebhookChangeDiffBuilder.ToJson(changes);

        Assert.Multiple(() =>
        {
            Assert.That(json, Is.EqualTo("""[{"field":"Name","before":"a","after":"b"},{"field":"SigningSecret","after":"(set)","secret":true}]"""));
            Assert.That(WebhookChangeDiffBuilder.FromJson(json), Is.EqualTo(changes));
        });
    }

    [Test]
    public void Webhook_Secret_Columns_Are_Not_Serialized_Or_Shown() =>
        // The real column lists used by the recorder.
        Assert.Multiple(() =>
        {
            Assert.That(IncomingWebhookInfo.SecretColumns, Does.Contain(nameof(IncomingWebhookInfo.IncomingWebhookSigningSecret)).And.Contain(nameof(IncomingWebhookInfo.IncomingWebhookApiKeyHash)));
            Assert.That(OutgoingWebhookInfo.SecretColumns, Does.Contain(nameof(OutgoingWebhookInfo.OutgoingWebhookTargetCredential)));
            Assert.That(IncomingWebhookInfo.TYPEINFO.SerializationSettings.ExcludedFieldNames, Is.SupersetOf(IncomingWebhookInfo.SecretColumns));
            Assert.That(OutgoingWebhookInfo.TYPEINFO.SerializationSettings.ExcludedFieldNames, Is.SupersetOf(OutgoingWebhookInfo.SecretColumns));
        });

    private static List<WebhookFieldChange> Build(Dictionary<string, object?> before, Dictionary<string, object?> after) =>
        [.. WebhookChangeDiffBuilder.Build(before, after, secrets, ignored)];
}
