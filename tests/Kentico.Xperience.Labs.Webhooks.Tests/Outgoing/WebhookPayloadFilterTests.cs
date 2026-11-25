using System.Text.Json;
using System.Text.Json.Nodes;

using Kentico.Xperience.Labs.Webhooks.Admin.Outgoing;

namespace Kentico.Xperience.Labs.Webhooks.Tests.Outgoing;

public class WebhookPayloadFilterTests
{
    private const string PAYLOAD = """
        {
          "contactGuid": "7b8f",
          "email": " Jane.Doe@Example.com ",
          "firstName": "Jane",
          "phone": "555",
          "address": { "city": "Brno", "street": "Nove sady", "zip": "60200" },
          "orders": [ { "id": 1, "price": 10, "card": "4111" }, { "id": 2, "price": 20, "card": "4222" } ],
          "aliases": [ "a@example.com", "b@example.com" ],
          "nothing": null
        }
        """;

    [Test]
    public void Without_Rules_Returns_Equal_Copy()
    {
        var input = Parse();

        var result = new WebhookPayloadFilter().Apply(input);

        Assert.Multiple(() =>
        {
            Assert.That(JsonNode.DeepEquals(result, input), Is.True);
            Assert.That(result, Is.Not.SameAs(input));
        });
    }

    [Test]
    public void Allow_Keeps_Only_Listed_Paths()
    {
        var result = new WebhookPayloadFilter()
            .Allow("contactGuid", "address.city", "orders.id")
            .Apply(Parse());

        Assert.That(result.ToJsonString(), Is.EqualTo("""{"contactGuid":"7b8f","address":{"city":"Brno"},"orders":[{"id":1},{"id":2}]}"""));
    }

    [Test]
    public void Allow_Is_Case_Insensitive()
    {
        var result = new WebhookPayloadFilter().Allow("FIRSTNAME").Apply(Parse());

        Assert.That(result.ToJsonString(), Is.EqualTo("""{"firstName":"Jane"}"""));
    }

    [Test]
    public void Remove_Drops_Paths_Including_In_Arrays()
    {
        var result = new WebhookPayloadFilter()
            .Remove("phone", "address.street", "orders.card", "missing.path")
            .Apply(Parse());

        Assert.Multiple(() =>
        {
            Assert.That(result["phone"], Is.Null);
            Assert.That(result.AsObject().ContainsKey("phone"), Is.False);
            Assert.That(result["address"]!.AsObject().ContainsKey("street"), Is.False);
            Assert.That(result["address"]!["city"]!.GetValue<string>(), Is.EqualTo("Brno"));
            Assert.That(result["orders"]!.AsArray().All(o => !o!.AsObject().ContainsKey("card")), Is.True);
        });
    }

    [Test]
    public void Hash_Replaces_Values_With_Normalized_Sha256()
    {
        var result = new WebhookPayloadFilter().Hash("email", "aliases", "nothing", "orders.price").Apply(Parse());

        Assert.Multiple(() =>
        {
            // SHA-256 of "jane.doe@example.com" (trimmed, lowercased).
            Assert.That(result["email"]!.GetValue<string>(), Is.EqualTo(WebhookPayloadFilter.HashValue("jane.doe@example.com")));
            Assert.That(result["email"]!.GetValue<string>(), Does.Match("^[0-9a-f]{64}$"));
            Assert.That(result["aliases"]![0]!.GetValue<string>(), Is.EqualTo(WebhookPayloadFilter.HashValue("a@example.com")));
            Assert.That(result["nothing"], Is.Null);
            Assert.That(result["orders"]![1]!["price"]!.GetValue<string>(), Is.EqualTo(WebhookPayloadFilter.HashValue("20")));
        });
    }

    [Test]
    public void HashValue_Is_Known_Sha256() =>
        // SHA-256("abc") from FIPS 180-2.
        Assert.That(WebhookPayloadFilter.HashValue(" ABC "), Is.EqualTo("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"));

    [Test]
    public void Rules_Combine_Allow_Then_Hash()
    {
        var result = new WebhookPayloadFilter().Allow("contactGuid", "email").Hash("email").Apply(Parse());

        Assert.Multiple(() =>
        {
            Assert.That(result.AsObject().Select(p => p.Key), Is.EqualTo(new[] { "contactGuid", "email" }));
            Assert.That(result["email"]!.GetValue<string>(), Has.Length.EqualTo(64));
        });
    }

    [Test]
    public void Input_Is_Not_Changed()
    {
        var input = Parse();
        string before = input.ToJsonString();

        new WebhookPayloadFilter().Allow("email").Hash("email").Apply(input);

        Assert.That(input.ToJsonString(), Is.EqualTo(before));
    }

    [Test]
    public void Apply_To_JsonElement()
    {
        var element = JsonDocument.Parse(PAYLOAD).RootElement;

        var result = new WebhookPayloadFilter().Allow("firstName").Apply(element);

        Assert.That(result.GetRawText(), Is.EqualTo("""{"firstName":"Jane"}"""));
    }

    [TestCase("")]
    [TestCase("a..b")]
    [TestCase(".a")]
    public void Invalid_Path_Throws(string path) => Assert.That(() => new WebhookPayloadFilter().Allow(path), Throws.ArgumentException);

    private static JsonNode Parse() => JsonNode.Parse(PAYLOAD)!;
}
