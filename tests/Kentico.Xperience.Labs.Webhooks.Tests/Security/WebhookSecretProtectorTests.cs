using Kentico.Xperience.Labs.Webhooks.Admin;
using Kentico.Xperience.Labs.Webhooks.Admin.Security;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Labs.Webhooks.Tests.Security;

public class WebhookSecretProtectorTests
{
    private const string KEY_A = "test-key-a-0123456789-0123456789-0123456789";
    private const string KEY_B = "test-key-b-0123456789-0123456789-0123456789";
    private const string SALT = "c4c6cc1d-3352-464b-9824-205521ccd29d";

    [Test]
    public void Protect_Unprotect_Round_Trips()
    {
        var protector = Create(KEY_A);
        string secret = StandardWebhooks.GenerateSecret();

        string protectedValue = protector.Protect(secret);

        Assert.Multiple(() =>
        {
            Assert.That(protectedValue, Does.StartWith("v1:"));
            Assert.That(protectedValue, Does.Not.Contain(secret));
            Assert.That(protector.Unprotect(protectedValue), Is.EqualTo(secret));
        });
    }

    [Test]
    public void Protect_Uses_A_New_Nonce_Each_Time()
    {
        var protector = Create(KEY_A);
        string first = protector.Protect("value");
        string second = protector.Protect("value");

        Assert.That(second, Is.Not.EqualTo(first));
    }

    [Test]
    public void Same_Key_In_Another_Instance_Decrypts()
    {
        string protectedValue = Create(KEY_A).Protect("value");

        Assert.That(Create(KEY_A).Unprotect(protectedValue), Is.EqualTo("value"));
    }

    [Test]
    public void Wrong_Key_Fails()
    {
        string protectedValue = Create(KEY_A).Protect("value");
        var other = Create(KEY_B);

        Assert.Multiple(() =>
        {
            Assert.That(() => other.Unprotect(protectedValue), Throws.TypeOf<WebhookSecretUnprotectException>());
            Assert.That(other.TryUnprotect(protectedValue, out string? plaintext), Is.False);
            Assert.That(plaintext, Is.Null);
        });
    }

    [Test]
    public void Tampered_Value_Fails()
    {
        var protector = Create(KEY_A);
        byte[] bytes = Convert.FromBase64String(protector.Protect("value")["v1:".Length..]);
        bytes[^1] ^= 0x01;
        string tampered = "v1:" + Convert.ToBase64String(bytes);

        Assert.That(() => protector.Unprotect(tampered), Throws.TypeOf<WebhookSecretUnprotectException>());
    }

    [TestCase("")]
    [TestCase("plain")]
    [TestCase("v2:AAAA")]
    [TestCase("v1:not base64")]
    [TestCase("v1:AAAA")]
    public void Malformed_Or_Unknown_Version_Fails(string value) => Assert.That(() => Create(KEY_A).Unprotect(value), Throws.TypeOf<WebhookSecretUnprotectException>());

    [Test]
    public void Falls_Back_To_Hash_String_Salt()
    {
        var protector = Create(null, SALT);

        Assert.Multiple(() =>
        {
            Assert.That(protector.UsesFallbackKey, Is.True);
            Assert.That(protector.Unprotect(protector.Protect("value")), Is.EqualTo("value"));
            Assert.That(Create(KEY_A, SALT).UsesFallbackKey, Is.False);
        });
    }

    [Test]
    public void Configured_Key_And_Salt_Fallback_Differ()
    {
        string protectedValue = Create(null, SALT).Protect("value");

        Assert.That(Create(KEY_A, SALT).TryUnprotect(protectedValue, out _), Is.False);
    }

    [Test]
    public void No_Key_Throws_On_Use()
    {
        var protector = Create(null);

        Assert.That(() => protector.Protect("value"), Throws.InvalidOperationException);
    }

    private static WebhookSecretProtector Create(string? key, string? salt = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [WebhookSecretProtector.HASH_STRING_SALT_KEY] = salt })
            .Build();

        return new WebhookSecretProtector(Options.Create(new KenticoLabsWebhooksOptions { SecretEncryptionKey = key }), configuration);
    }
}
