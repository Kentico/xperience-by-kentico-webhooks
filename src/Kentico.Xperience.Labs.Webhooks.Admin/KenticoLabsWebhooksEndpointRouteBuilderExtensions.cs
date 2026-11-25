using System.Buffers;
using System.Globalization;

using Kentico.Xperience.Labs.Webhooks.Admin.Incoming;
using Kentico.Xperience.Labs.Webhooks.Admin.Incoming.Pipeline;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Kentico.Xperience.Labs.Webhooks.Admin;

/// <summary>
/// Maps the incoming webhook endpoint.
/// </summary>
public static class KenticoLabsWebhooksEndpointRouteBuilderExtensions
{
    /// <summary>
    /// Maps <c>POST /webhooks/in/{webhookGuid}</c>, the endpoint external systems call for incoming webhooks.
    /// Anonymous (the per-webhook secret or API key is the credential), no antiforgery, <c>Cache-Control: no-store</c>.
    /// Call it after <c>app.UseKentico()</c>. The client address for IP allowlists is <c>HttpContext.Connection.RemoteIpAddress</c>,
    /// so behind a proxy or CDN configure the ASP.NET Core forwarded headers middleware first.
    /// </summary>
    /// <param name="endpoints">The application.</param>
    /// <returns>The endpoint builder, for example to add a host requirement.</returns>
    /// <example>
    /// <code>
    /// app.UseKentico();
    /// // ...
    /// app.MapKenticoLabsWebhooks();
    /// app.Kentico().MapRoutes();
    /// </code>
    /// </example>
    public static IEndpointConventionBuilder MapKenticoLabsWebhooks(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var state = endpoints.ServiceProvider.GetService<IncomingWebhookEndpointState>()
            ?? throw new InvalidOperationException("Call services.AddKenticoLabsWebhooks() before app.MapKenticoLabsWebhooks().");
        state.MarkMapped();

        return endpoints
            .MapPost(IncomingWebhookEndpoint.ROUTE_TEMPLATE, HandleAsync)
            .AllowAnonymous()
            .DisableAntiforgery()
            .ExcludeFromDescription()
            .WithDisplayName("Kentico Labs Webhooks: incoming webhook");
    }

    private static async Task HandleAsync(HttpContext http, Guid webhookGuid)
    {
        // Error responses carry their own body; never re-executed as HTML error pages.
        if (http.Features.Get<IStatusCodePagesFeature>() is { } statusCodePages)
        {
            statusCodePages.Enabled = false;
        }

        var handler = http.RequestServices.GetRequiredService<IncomingWebhookRequestHandler>();
        var request = http.Request;
        var incoming = new IncomingWebhookRequest
        {
            WebhookGuid = webhookGuid,
            Method = request.Method,
            Url = $"{request.Scheme}://{request.Host}{request.PathBase}{request.Path}",
            Headers = request.Headers.ToDictionary(h => h.Key, h => h.Value.ToString(), StringComparer.OrdinalIgnoreCase),
            ContentLength = request.ContentLength,
            ContentType = request.ContentType,
            RemoteIpAddress = http.Connection.RemoteIpAddress,
            ReadBodyAsync = (maxBytes, cancellationToken) => ReadBodyAsync(http, maxBytes, cancellationToken),
        };

        var response = await handler.HandleAsync(incoming, http.RequestAborted);

        http.Response.StatusCode = response.StatusCode;
        http.Response.Headers.CacheControl = "no-store";
        if (response.RetryAfter is { } retryAfter)
        {
            http.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        }
        if (response.Body is not null)
        {
            http.Response.ContentType = response.ContentType ?? "text/plain; charset=utf-8";
            await http.Response.WriteAsync(response.Body, http.RequestAborted);
        }
    }

    // Buffer sizes of ReadBodyAsync. The claimed Content-Length only sizes the buffer up to INITIAL_BUFFER_BYTES: memory
    // grows with the bytes actually received, so a caller cannot reserve the payload limit by claiming it.
    private const int INITIAL_BUFFER_BYTES = 16 * 1024;
    private const int CHUNK_BYTES = 16 * 1024;

    // Reads at most maxBytes; null when the body is longer. The caller's token carries the read deadline.
    private static async Task<byte[]?> ReadBodyAsync(HttpContext http, int maxBytes, CancellationToken cancellationToken)
    {
        // Lets a per-webhook limit above the server default (Kestrel: 30 MB) through; our own check below enforces it.
        if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } sizeFeature)
        {
            sizeFeature.MaxRequestBodySize = (long)maxBytes + 1;
        }

        int initial = http.Request.ContentLength is { } length and > 0 ? (int)Math.Min(length, Math.Min(maxBytes, INITIAL_BUFFER_BYTES)) : 4096;
        using var buffer = new MemoryStream(initial);
        byte[] chunk = ArrayPool<byte>.Shared.Rent(CHUNK_BYTES);
        try
        {
            int read;
            while ((read = await http.Request.Body.ReadAsync(chunk.AsMemory(0, CHUNK_BYTES), cancellationToken)) > 0)
            {
                if (buffer.Length + read > maxBytes)
                {
                    return null;
                }
                await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken);
            }
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return null;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunk);
        }

        return buffer.ToArray();
    }
}
