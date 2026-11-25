using System.Text;
using System.Text.Json;

using Kentico.Xperience.Labs.Webhooks.Admin.Logging;
using Kentico.Xperience.Labs.Webhooks.Admin.Transport;

using Microsoft.Extensions.Configuration;

namespace Kentico.Xperience.Labs.Webhooks.Tests.Outgoing;

public class WebhookTransportResolverTests
{
    [Test]
    public void Auto_Uses_Azure_When_An_Account_Is_Configured()
    {
        var result = WebhookTransportResolver.Resolve(WebhookTransport.Auto, true);

        Assert.Multiple(() =>
        {
            Assert.That(result.Effective, Is.EqualTo(WebhookTransport.AzureStorageQueue));
            Assert.That(result.IsAutoFallback, Is.False);
        });
    }

    [Test]
    public void Auto_Falls_Back_To_Database()
    {
        var result = WebhookTransportResolver.Resolve(WebhookTransport.Auto, false);

        Assert.Multiple(() =>
        {
            Assert.That(result.Effective, Is.EqualTo(WebhookTransport.Database));
            Assert.That(result.IsAutoFallback, Is.True);
            Assert.That(result.Reason, Does.Contain("no Azure storage account"));
        });
    }

    [Test]
    public void Azure_Without_Account_Fails_Fast() =>
        Assert.That(() => WebhookTransportResolver.Resolve(WebhookTransport.AzureStorageQueue, false), Throws.InvalidOperationException.With.Message.Contains("CMSAzureAccountName"));

    [TestCase(WebhookTransport.Database, false, WebhookTransport.Database)]
    [TestCase(WebhookTransport.Database, true, WebhookTransport.Database)]
    [TestCase(WebhookTransport.AzureStorageQueue, true, WebhookTransport.AzureStorageQueue)]
    [TestCase(WebhookTransport.Custom, true, WebhookTransport.Custom)]
    public void Explicit_Transports_Are_Kept(WebhookTransport configured, bool account, WebhookTransport expected) =>
        Assert.That(WebhookTransportResolver.Resolve(configured, account).Effective, Is.EqualTo(expected));

    [Test]
    public void Account_Settings_Read_CMSAzure_Keys_With_Default_Endpoints()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["CMSAzureAccountName"] = "acme",
            ["CMSAzureSharedKey"] = "a2V5",
        }).Build();

        var account = AzureStorageAccountSettings.FromConfiguration(configuration);

        Assert.Multiple(() =>
        {
            Assert.That(account, Is.Not.Null);
            Assert.That(account!.QueueEndpoint, Is.EqualTo(new Uri("https://acme.queue.core.windows.net")));
            Assert.That(account.BlobEndpoint, Is.EqualTo(new Uri("https://acme.blob.core.windows.net")));
            Assert.That(account.ToString(), Does.Not.Contain("a2V5"), "The shared key is never printed.");
        });
    }

    [Test]
    public void Account_Settings_Use_Configured_Endpoints_And_Need_Name_And_Key()
    {
        var configured = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["CMSAzureAccountName"] = "devstoreaccount1",
            ["CMSAzureSharedKey"] = "a2V5",
            ["CMSAzureQueueEndPoint"] = "http://127.0.0.1:10101/devstoreaccount1/",
        }).Build();
        var missingKey = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["CMSAzureAccountName"] = "acme",
        }).Build();

        Assert.Multiple(() =>
        {
            Assert.That(AzureStorageAccountSettings.FromConfiguration(configured)!.QueueEndpoint, Is.EqualTo(new Uri("http://127.0.0.1:10101/devstoreaccount1")));
            Assert.That(AzureStorageAccountSettings.FromConfiguration(missingKey), Is.Null);
        });
    }

    [Test]
    public void Queue_Names_Use_The_Prefix()
    {
        var names = new WebhookQueueNames("kentico-labs-webhooks");

        Assert.Multiple(() =>
        {
            Assert.That(names.Outgoing, Is.EqualTo("kentico-labs-webhooks-outgoing"));
            Assert.That(names.Incoming, Is.EqualTo("kentico-labs-webhooks-incoming"));
            Assert.That(names.IncomingBlobContainer, Is.EqualTo("kentico-labs-webhooks-incoming"));
            Assert.That(WebhookQueueNames.DeadLetter(names.Outgoing), Is.EqualTo("kentico-labs-webhooks-outgoing-dead-letter"));
        });
    }

    [Test]
    public void Dead_Letter_Body_Round_Trips()
    {
        var letter = new WebhookDeadLetter("42", "failed", 3, DateTimeOffset.UnixEpoch);

        Assert.Multiple(() =>
        {
            Assert.That(WebhookDeadLetter.TryParse(letter.ToJson()), Is.EqualTo(letter));
            Assert.That(WebhookDeadLetter.TryParse("not json"), Is.Null);
        });
    }
}

public class WebhookCallLogRedactorTests
{
    private static WebhookCallLogRedactor Redactor(int maxBytes = 1000) =>
        new(["Authorization", "webhook-signature"], ["email", "password"], maxBytes);

    [Test]
    public void Redacts_Configured_Headers_Case_Insensitively()
    {
        string? json = Redactor().RedactHeaders([new("authorization", "Bearer secret"), new("Webhook-Signature", "v1,abc"), new("webhook-id", "msg_1")]);
        var headers = JsonSerializer.Deserialize<Dictionary<string, string>>(json!)!;

        Assert.Multiple(() =>
        {
            Assert.That(headers["authorization"], Is.EqualTo(WebhookCallLogRedactor.REDACTED));
            Assert.That(headers["Webhook-Signature"], Is.EqualTo(WebhookCallLogRedactor.REDACTED));
            Assert.That(headers["webhook-id"], Is.EqualTo("msg_1"));
            Assert.That(json, Does.Not.Contain("secret"));
        });
    }

    [Test]
    public void Redacts_Json_Fields_At_Any_Depth()
    {
        string body = """{"data":{"Email":"a@example.com","items":[{"password":"x","name":"n"}]}}""";

        string? result = Redactor().RedactBody(Encoding.UTF8.GetBytes(body), "application/json");

        Assert.That(result, Is.EqualTo("""{"data":{"Email":"[redacted]","items":[{"password":"[redacted]","name":"n"}]}}"""));
    }

    [Test]
    public void Leaves_Non_Json_Text_Alone_And_Summarizes_Binary() => Assert.Multiple(() =>
                                                                           {
                                                                               Assert.That(Redactor().RedactBody("email=a@example.com"u8.ToArray(), "text/plain"), Is.EqualTo("email=a@example.com"));
                                                                               Assert.That(Redactor().RedactBody(new byte[] { 0xff, 0xfe, 0x00 }, "application/octet-stream"), Does.StartWith("[binary body, 3 bytes"));
                                                                               Assert.That(Redactor().RedactBody(ReadOnlyMemory<byte>.Empty, null), Is.Null);
                                                                           });

    [Test]
    public void Truncates_To_Byte_Budget_On_Character_Boundary()
    {
        string text = new string('a', 8) + "€€";

        string result = Redactor(maxBytes: 10).Truncate(text);

        Assert.Multiple(() =>
        {
            // 8 + one 3-byte "€" would be 11 bytes, so the cut is after the a's.
            Assert.That(result, Does.StartWith("aaaaaaaa…"));
            Assert.That(result, Does.Contain("truncated 6 of 14 bytes"));
            Assert.That(Redactor(maxBytes: 100).Truncate(text), Is.EqualTo(text));
        });
    }
}
