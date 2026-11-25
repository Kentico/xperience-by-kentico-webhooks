using Kentico.Xperience.Labs.Webhooks.Admin;
using Kentico.Xperience.Labs.Webhooks.Admin.Data;
using Kentico.Xperience.Labs.Webhooks.Admin.Security;

using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Labs.Webhooks.Tests.Security;

public class WebhookSecretProtectorTests
{
    private const string KEY_A = "test-key-a-0123456789-0123456789-0123456789";
    private const string KEY_B = "test-key-b-0123456789-0123456789-0123456789";

    private static readonly Guid webhookGuid = Guid.Parse("6f1c1e3a-7d5b-4f0e-9a51-2a8c0d3e4b10");

    private static readonly WebhookSecretContext context =
        new(OutgoingWebhookInfo.OBJECT_TYPE, webhookGuid, nameof(OutgoingWebhookInfo.OutgoingWebhookSigningSecret));

    [Test]
    public void Protect_Unprotect_Round_Trips()
    {
        var protector = Create(KEY_A);
        string secret = StandardWebhooks.GenerateSecret();

        string protectedValue = protector.Protect(secret, context);

        Assert.Multiple(() =>
        {
            Assert.That(protectedValue, Does.StartWith("v1:"));
            Assert.That(protectedValue, Does.Not.Contain(secret));
            Assert.That(protector.Unprotect(protectedValue, context), Is.EqualTo(secret));
        });
    }

    [Test]
    public void Protect_Uses_A_New_Nonce_Each_Time()
    {
        var protector = Create(KEY_A);
        string first = protector.Protect("value", context);
        string second = protector.Protect("value", context);

        Assert.That(second, Is.Not.EqualTo(first));
    }

    [Test]
    public void Same_Key_In_Another_Instance_Decrypts()
    {
        string protectedValue = Create(KEY_A).Protect("value", context);

        Assert.That(Create(KEY_A).Unprotect(protectedValue, context), Is.EqualTo("value"));
    }

    [Test]
    public void Wrong_Key_Fails()
    {
        string protectedValue = Create(KEY_A).Protect("value", context);
        var other = Create(KEY_B);

        Assert.Multiple(() =>
        {
            Assert.That(() => other.Unprotect(protectedValue, context), Throws.TypeOf<WebhookSecretUnprotectException>());
            Assert.That(other.TryUnprotect(protectedValue, context, out string? plaintext), Is.False);
            Assert.That(plaintext, Is.Null);
        });
    }

    [Test]
    public void Tampered_Value_Fails()
    {
        var protector = Create(KEY_A);
        byte[] bytes = Convert.FromBase64String(protector.Protect("value", context)["v1:".Length..]);
        bytes[^1] ^= 0x01;
        string tampered = "v1:" + Convert.ToBase64String(bytes);

        Assert.That(() => protector.Unprotect(tampered, context), Throws.TypeOf<WebhookSecretUnprotectException>());
    }

    [Test]
    public void Value_Copied_To_Another_Row_Fails()
    {
        var protector = Create(KEY_A);
        string protectedValue = protector.Protect("value", context);

        Assert.Multiple(() =>
        {
            Assert.That(protector.TryUnprotect(protectedValue, context with { ObjectGuid = Guid.NewGuid() }, out _), Is.False);
            Assert.That(() => protector.Unprotect(protectedValue, context with { ObjectGuid = Guid.NewGuid() }), Throws.TypeOf<WebhookSecretUnprotectException>());
        });
    }

    [Test]
    public void Value_Copied_To_Another_Column_Fails()
    {
        var protector = Create(KEY_A);
        string protectedValue = protector.Protect("value", context);

        Assert.Multiple(() =>
        {
            Assert.That(protector.TryUnprotect(protectedValue, context with { ColumnName = nameof(OutgoingWebhookInfo.OutgoingWebhookTargetCredential) }, out _), Is.False);
            Assert.That(protector.TryUnprotect(protectedValue, context with { ColumnName = nameof(OutgoingWebhookInfo.OutgoingWebhookSigningSecretPrevious) }, out _), Is.False);
        });
    }

    [Test]
    public void Value_Copied_To_Another_Object_Type_Fails()
    {
        var protector = Create(KEY_A);
        string protectedValue = protector.Protect("value", context);

        Assert.That(protector.TryUnprotect(protectedValue, context with { ObjectType = IncomingWebhookInfo.OBJECT_TYPE }, out _), Is.False);
    }

    [Test]
    public void Associated_Data_Is_Unambiguous()
    {
        // Moving characters between parts must change the associated data.
        byte[] first = WebhookSecretProtector.AssociatedData(new("ab", webhookGuid, "c"));
        byte[] second = WebhookSecretProtector.AssociatedData(new("a", webhookGuid, "bc"));

        Assert.That(second, Is.Not.EqualTo(first));
    }

    [Test]
    public void Incomplete_Context_Is_Rejected()
    {
        var protector = Create(KEY_A);
        string protectedValue = protector.Protect("value", context);

        Assert.Multiple(() =>
        {
            Assert.That(() => protector.Protect("value", context with { ObjectGuid = Guid.Empty }), Throws.ArgumentException);
            Assert.That(() => protector.Protect("value", context with { ColumnName = string.Empty }), Throws.ArgumentException);
            Assert.That(() => protector.Protect("value", default), Throws.ArgumentException);
            Assert.That(protector.TryUnprotect(protectedValue, context with { ObjectGuid = Guid.Empty }, out _), Is.False);
        });
    }

    [TestCase("")]
    [TestCase("plain")]
    [TestCase("v2:AAAA")]
    [TestCase("v1:not base64")]
    [TestCase("v1:AAAA")]
    public void Malformed_Or_Unknown_Version_Fails(string value) => Assert.That(() => Create(KEY_A).Unprotect(value, context), Throws.TypeOf<WebhookSecretUnprotectException>());

    [Test]
    public void No_Key_Throws_On_Use()
    {
        var protector = Create(null);

        Assert.That(() => protector.Protect("value", context), Throws.InvalidOperationException);
    }

    private static WebhookSecretProtector Create(string? key) =>
        new(Options.Create(new KenticoLabsWebhooksOptions { SecretEncryptionKey = key }));
}
