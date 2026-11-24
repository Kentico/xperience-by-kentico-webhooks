using Microsoft.Extensions.DependencyInjection;

namespace Kentico.Xperience.Labs.Webhooks.Tests;

public class WebhooksServiceCollectionExtensionsTests
{
    [Test]
    public void AddWebhooks_Returns_Same_ServiceCollection()
    {
        var services = new ServiceCollection();

        var result = services.AddWebhooks();

        Assert.That(result, Is.SameAs(services));
    }
}
