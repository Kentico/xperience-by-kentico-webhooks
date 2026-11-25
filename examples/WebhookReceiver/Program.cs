using WebhookReceiver;

// External system simulator for webhook tests (no Xperience dependency). Two roles:
//   receiver: /endpoints and /hooks record outgoing webhooks from Xperience, verify their Standard
//             Webhooks signatures, and fail or delay on request
//   sender:   /send signs and posts incoming webhooks to Xperience and records the exchange under /sent
// Everything is stored as JSON files under Receiver:DataPath (default App_Data/receiver). See README.md.

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<FileStore>();
builder.Services.AddSingleton<Sender>();
builder.Services.AddHttpClient(Sender.HttpClientName)
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
    {
        AllowAutoRedirect = false,
        // Local Xperience may use the ASP.NET Core development certificate
        ServerCertificateCustomValidationCallback = (request, _, _, errors) =>
            errors == System.Net.Security.SslPolicyErrors.None || request.RequestUri?.IsLoopback == true,
    });

var app = builder.Build();

app.Logger.LogInformation("Recording to {DataPath}", app.Services.GetRequiredService<FileStore>().DataPath);

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

// Endpoint names are file names: reject anything else before a handler runs
var named = app.MapGroup("").AddEndpointFilter(async (context, next) =>
    context.HttpContext.GetRouteValue("name") is string name && !FileStore.IsValidName(name)
        ? Results.BadRequest(new { error = "Endpoint names may contain only letters, digits, '.', '_' and '-' (max 100)." })
        : await next(context));

named.MapPut("/endpoints/{name}", (string name, EndpointConfig config, FileStore store) =>
    !string.IsNullOrEmpty(config.Secret) && !StandardWebhooks.TryDecodeSecret(config.Secret, out _)
        ? Results.BadRequest(new { error = "secret must be whsec_<base64>." })
        : Results.Ok(store.SaveEndpoint(name, config)));

named.MapGet("/endpoints/{name}", (string name, FileStore store) =>
    store.GetEndpoint(name) is { } config ? Results.Ok(config) : Results.NotFound());

named.MapDelete("/endpoints/{name}", (string name, FileStore store) =>
    store.DeleteEndpoint(name) ? Results.NoContent() : Results.NotFound());

// Records any method a transformer may choose; an endpoint does not need to be configured first
named.MapMethods("/hooks/{name}", ["POST", "PUT", "PATCH", "DELETE"], ReceiveHook);

named.MapGet("/hooks/{name}/requests", (string name, string? since, FileStore store) =>
    Results.Ok(store.ListHookRequests(name, since)));

named.MapDelete("/hooks/{name}/requests", (string name, FileStore store) =>
{
    store.ClearHookRequests(name);
    return Results.NoContent();
});

app.MapPost("/send", async (SendRequest request, Sender sender, CancellationToken cancellationToken) =>
    ValidateSend(request) ?? Results.Ok(await sender.Send(request, cancellationToken)));

app.MapPost("/send/batch", async (BatchSendRequest request, Sender sender, CancellationToken cancellationToken) =>
    request.Count is < 1 or > 10_000 || request.Parallelism is < 1 or > 100
        ? Results.BadRequest(new { error = "count must be 1-10000 and parallelism 1-100." })
        : ValidateSend(request) ?? Results.Ok(await sender.SendBatch(request, cancellationToken)));

app.MapGet("/sent", (string? since, FileStore store) => Results.Ok(store.ListSent(since)));

app.MapDelete("/sent", (FileStore store) =>
{
    store.ClearSent();
    return Results.NoContent();
});

await app.RunAsync();

static async Task<IResult> ReceiveHook(string name, HttpRequest request, FileStore store, CancellationToken cancellationToken)
{
    var receivedAt = DateTimeOffset.UtcNow;
    using var buffer = new MemoryStream();
    await request.Body.CopyToAsync(buffer, cancellationToken);

    var record = store.RecordHook(name, receivedAt, request.Method, request.Path, request.QueryString.Value ?? "", HeaderMap.From(request.Headers), buffer.ToArray());

    if (record.Response.DelayMs > 0)
    {
        try
        {
            await Task.Delay(record.Response.DelayMs, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // The sender gave up (timeout test); nothing to answer
            return Results.Empty;
        }
    }

    return Results.Content(record.Response.Body, "application/json", statusCode: record.Response.Status);
}

static IResult? ValidateSend(SendRequest request)
{
    if (!Uri.TryCreate(request.Url, UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https"))
    {
        return Results.BadRequest(new { error = "url must be an absolute http(s) URL." });
    }

    if (!string.IsNullOrEmpty(request.Secret) && !StandardWebhooks.TryDecodeSecret(request.Secret, out _))
    {
        return Results.BadRequest(new { error = "secret must be whsec_<base64>." });
    }

    return null;
}
