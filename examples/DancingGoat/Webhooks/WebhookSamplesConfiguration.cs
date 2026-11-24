#nullable enable

using System.Text.Json;
using System.Threading;

using Kentico.Xperience.Labs.Webhooks.Admin;
using Kentico.Xperience.Labs.Webhooks.Admin.Outgoing;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace DancingGoat.Webhooks;

/// <summary>
/// Registers the webhooks library with the sample transformer and processor, and (Development and CI only) an endpoint that raises
/// custom events, which shows <see cref="IWebhookEventPublisher"/> and lets the e2e tests raise events on demand.
/// Kept out of 'Program.cs' so Dancing Goat template updates do not conflict with it.
/// </summary>
public static class WebhookSamplesConfiguration
{
    /// <summary>
    /// Route of the custom event endpoint: <c>POST /dancinggoat-webhooks/events/{name}</c> with a JSON body (the event data)
    /// and an optional <c>orderingKey</c> query parameter. Raises <c>custom.{name}</c>.
    /// </summary>
    public const string CUSTOM_EVENT_ROUTE = "/dancinggoat-webhooks/events/{name}";

    public static IKenticoLabsWebhooksBuilder AddDancingGoatWebhooks(this IServiceCollection services) =>
        services.AddKenticoLabsWebhooks()
            .AddOutgoingTransformer<ChatMessageTransformer>(ChatMessageTransformer.CODE_NAME, ChatMessageTransformer.DISPLAY_NAME)
            .AddIncomingProcessor<ContactUpsertProcessor>(ContactUpsertProcessor.CODE_NAME, ContactUpsertProcessor.DISPLAY_NAME);

    public static void MapDancingGoatWebhookSamples(this WebApplication app)
    {
        // Unauthenticated: never map it outside local development and CI.
        if (!app.Environment.IsDevelopment() && !app.Environment.IsEnvironment("CI"))
        {
            return;
        }

        app.MapPost(CUSTOM_EVENT_ROUTE, async (string name, string? orderingKey, JsonElement data, IWebhookEventPublisher publisher, CancellationToken cancellationToken) =>
        {
            await publisher.PublishAsync(name, data, orderingKey, cancellationToken);
            return Results.Accepted();
        });
    }
}
