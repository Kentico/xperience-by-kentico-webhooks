using System.Text;
using System.Text.Json;

using Kentico.Xperience.Labs.Webhooks.Admin.Outgoing;

namespace Kentico.Xperience.Labs.Webhooks.Tests.Operations;

public class WebhookTestMarkerTests
{
    private static WebhookEnvelope Envelope(bool isTest) => new()
    {
        Id = "msg_abc",
        Type = "webhook.ping",
        Timestamp = new DateTimeOffset(2026, 11, 24, 10, 0, 0, TimeSpan.Zero),
        Data = JsonDocument.Parse("""{"message":"hi"}""").RootElement,
        IsTest = isTest,
    };

    [Test]
    public void Test_Payload_Has_Top_Level_Test_True() =>
        Assert.That(
            Encoding.UTF8.GetString(Envelope(isTest: true).ToPayloadJson()),
            Is.EqualTo("""{"type":"webhook.ping","timestamp":"2026-11-24T10:00:00.000Z","test":true,"data":{"message":"hi"}}"""));

    [Test]
    public void Real_Events_Have_No_Test_Field()
    {
        var envelope = Envelope(isTest: false);
        using var payload = JsonDocument.Parse(envelope.ToPayloadJson());
        using var batch = JsonDocument.Parse(PassthroughWebhookTransformer.ToBatchPayloadJson([envelope]));

        Assert.Multiple(() =>
        {
            Assert.That(payload.RootElement.TryGetProperty("test", out _), Is.False);
            Assert.That(batch.RootElement[0].TryGetProperty("test", out _), Is.False);
            Assert.That(envelope.ToStorageJson(), Does.Not.Contain("isTest"));
        });
    }

    [Test]
    public void Test_Marker_Survives_Storage_Round_Trip() =>
        Assert.That(WebhookEnvelope.FromStorageJson(Envelope(isTest: true).ToStorageJson()).IsTest, Is.True);
}
