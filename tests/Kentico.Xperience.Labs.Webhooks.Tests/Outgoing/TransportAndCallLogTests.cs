using System.Text.Json;

using Kentico.Xperience.Labs.Webhooks.Admin.Data;
using Kentico.Xperience.Labs.Webhooks.Admin.Logging;
using Kentico.Xperience.Labs.Webhooks.Admin.Operations;
using Kentico.Xperience.Labs.Webhooks.Admin.Outgoing.Delivery;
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
    private static WebhookCallLogRedactor Redactor(int maxBytes = 1000) => new(maxBytes);

    [Test]
    public void Redacts_The_Fixed_Header_List_Case_Insensitively()
    {
        string? json = WebhookCallLogRedactor.RedactHeaders(
        [
            new("authorization", "Bearer secret1"),
            new("Proxy-Authorization", "Basic secret2"),
            new("cookie", "a=secret3"),
            new("Set-Cookie", "b=secret4"),
            new("Webhook-Signature", "v1,secret5"),
            new("x-api-key", "secret6"),
            new("webhook-id", "msg_1"),
        ]);
        var headers = JsonSerializer.Deserialize<Dictionary<string, string>>(json!)!;

        Assert.Multiple(() =>
        {
            foreach (string name in new[] { "authorization", "Proxy-Authorization", "cookie", "Set-Cookie", "Webhook-Signature", "x-api-key" })
            {
                Assert.That(headers[name], Is.EqualTo(WebhookCallLogRedactor.REDACTED), name);
            }
            Assert.That(headers["webhook-id"], Is.EqualTo("msg_1"));
            Assert.That(json, Does.Not.Contain("secret"));
        });
    }

    [Test]
    public void Bodies_Are_Kept_As_Text_And_Binary_Is_Summarized() => Assert.Multiple(() =>
    {
        Assert.That(Redactor().RedactBody("""{"email":"a@example.com"}"""u8.ToArray(), "application/json"), Is.EqualTo("""{"email":"a@example.com"}"""));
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

    [TestCase("https://example.com/hooks/abc", "https://example.com/hooks/abc")]
    [TestCase("https://example.com/api?code=s3cret", "https://example.com/api?code=[redacted]")]
    [TestCase("https://example.com/api?code=s3cret&sig=x%3Dy&empty=", "https://example.com/api?code=[redacted]&sig=[redacted]&empty=")]
    [TestCase("https://example.com/api?s3cret", "https://example.com/api?[redacted]")]
    [TestCase("https://example.com/api?a=1&&b=2", "https://example.com/api?a=[redacted]&&b=[redacted]")]
    [TestCase("https://example.com/api?", "https://example.com/api?")]
    [TestCase("https://example.com/api?a=1#s3cret", "https://example.com/api?a=[redacted]#[redacted]")]
    [TestCase("https://example.com/api#frag?x=1", "https://example.com/api#[redacted]")]
    [TestCase("/webhooks/incoming/abc?token=s3cret", "/webhooks/incoming/abc?token=[redacted]")]
    public void MaskUrl_Keeps_Path_And_Keys_And_Masks_Values(string url, string expected) =>
        Assert.That(WebhookCallLogRedactor.MaskUrl(url), Is.EqualTo(expected));

    [Test]
    public void Stored_Url_Is_Masked_Then_Cut_To_The_Column_Size()
    {
        string url = "https://example.com/" + new string('p', 2500) + "?code=s3cret";

        Assert.Multiple(() =>
        {
            Assert.That(WebhookCallLogWriter.StoredUrl("https://example.com/api?code=s3cret"), Is.EqualTo("https://example.com/api?code=[redacted]"));
            Assert.That(WebhookCallLogWriter.StoredUrl(url), Has.Length.EqualTo(2000).And.Not.Contain("s3cret"));
        });
    }
}

public class OutgoingCredentialRedactionTests
{
    private const string SECRET = "s3cret-token-value";

    private static List<KeyValuePair<string, string>> SentHeaders(string credentialHeader) =>
    [
        new(credentialHeader, SECRET),
        new("Authorization", $"Bearer {SECRET}"),
        new("webhook-id", "msg_1"),
        new("Content-Type", "application/json"),
    ];

    [Test]
    public void Sender_Redacts_A_Custom_Credential_Header_And_Authorization()
    {
        var recorded = WebhookRequestSender.RedactCredentials(SentHeaders("X-Partner-Token"), "x-partner-token");

        Assert.Multiple(() =>
        {
            Assert.That(recorded.Single(h => h.Key == "X-Partner-Token").Value, Is.EqualTo(WebhookCallLogRedactor.REDACTED));
            Assert.That(recorded.Single(h => h.Key == "Authorization").Value, Is.EqualTo(WebhookCallLogRedactor.REDACTED));
            Assert.That(recorded.Single(h => h.Key == "webhook-id").Value, Is.EqualTo("msg_1"));
            Assert.That(recorded.Select(h => h.Value), Has.None.Contains(SECRET));
        });
    }

    [Test]
    public void Custom_Credential_Header_Is_Not_In_The_Call_Log_Or_Test_Console_Output()
    {
        var entry = new WebhookCallLogEntry
        {
            Direction = WebhookCallDirection.Outgoing,
            WebhookId = 1,
            WebhookGuid = Guid.NewGuid(),
            Status = WebhookCallStatus.Failed,
            RequestUrl = "https://example.com/hook?code=abc",
            RequestHeaders = WebhookRequestSender.RedactCredentials(SentHeaders("X-Partner-Token"), "X-Partner-Token"),
            RequestBody = """{"type":"webhook.ping"}"""u8.ToArray(),
            RequestContentType = "application/json",
            ResponseBody = "nope"u8.ToArray(),
        };

        string? stored = WebhookCallLogRedactor.RedactHeaders(entry.RequestHeaders);
        var shown = WebhookTestConsoleCall.FromEntry(entry, new WebhookCallLogRedactor(1000));

        Assert.Multiple(() =>
        {
            Assert.That(stored, Does.Contain("X-Partner-Token").And.Not.Contain(SECRET));
            Assert.That(shown.RequestHeaders, Does.Contain("X-Partner-Token").And.Contain(WebhookCallLogRedactor.REDACTED).And.Not.Contain(SECRET));
            Assert.That(shown.RequestUrl, Is.EqualTo("https://example.com/hook?code=[redacted]"));
            Assert.That(shown.RequestBody, Is.EqualTo("""{"type":"webhook.ping"}"""));
            Assert.That(shown.ResponseBody, Is.EqualTo("nope"));
        });
    }
}
