using Microsoft.Extensions.Configuration;

// Runs everything DancingGoat needs for local development: `aspire run` from the repository root.
//
// SQL Server ("Sql:UseExistingServer" in appsettings.json, AppHost user secrets, or environment):
//   true  (default) DancingGoat uses its own connection string from user secrets
//                   (scripts/Initialize-Database.ps1 or the setup-local skill)
//   false           a persistent Azure SQL Database container; the database is created on first run
//
// Mailpit ("Mail:UseExistingServer", same sources):
//   true  (default) DancingGoat sends to the machine-wide Mailpit from its appsettings (localhost:1025),
//                   shared by every project; the dashboard links its inbox
//   false           a Mailpit container for this run only
//
// Webhooks transport ("Webhooks:Transport", same sources), passed to DancingGoat as KenticoLabsWebhooks:Transport:
//   AzureStorageQueue (default) an Azurite container; DancingGoat's CMSAzure* keys point at it
//   Database                    the database table; no Azurite, no CMSAzure* keys
//
// Webhooks environment ("Webhooks:EnvironmentName", "Webhooks:SecretEncryptionKey", same sources): optional overrides
// of KenticoLabsWebhooks:EnvironmentName and :SecretEncryptionKey for the disabled-on-restore tests.

var builder = DistributedApplication.CreateBuilder(args);

var repositoryRoot = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", ".."));

var dancingGoat = builder.AddDotnetProject("dancinggoat", Path.Combine(repositoryRoot, "examples", "DancingGoat", "DancingGoat.csproj"))
    .WithUrls(context =>
    {
        // HTTPS when DancingGoat's launch profile has an https URL (see "HTTPS" in docs/Contributing-Setup.md)
        if ((context.Urls.FirstOrDefault(url => url.Endpoint?.EndpointName == "https")
            ?? context.Urls.FirstOrDefault(url => url.Endpoint?.EndpointName == "http")) is { } site)
        {
            site.DisplayText = "Live site";
            context.Urls.Add(new() { Url = $"{site.Url.TrimEnd('/')}/admin", DisplayText = "Administration", Endpoint = site.Endpoint });
        }
    });

if (builder.Configuration.GetValue("Mail:UseExistingServer", true))
{
    // Not started or stopped by Aspire: docker run -d --name mailpit -p 1025:1025 -p 8025:8025 axllent/mailpit
    builder.AddExternalService("mailpit", "http://localhost:8025")
        .WithHttpHealthCheck("/");
}
else
{
    var mailpit = builder.AddMailPit("mailpit");

    dancingGoat
        .WithEnvironment("SmtpOptions__Server__Host", mailpit.GetEndpoint("smtp").Property(EndpointProperty.Host))
        .WithEnvironment("SmtpOptions__Server__Port", mailpit.GetEndpoint("smtp").Property(EndpointProperty.Port))
        .WaitFor(mailpit);
}

if (!builder.Configuration.GetValue("Sql:UseExistingServer", true))
{
    const string databaseName = "xperience-by-kentico-webhooks";

    // The Azure SQL Database container (public preview) in place of the default SQL Server image: Xperience
    // SaaS runs on Azure SQL Database. Only a :latest tag is published.
    var sql = builder.AddSqlServer("sql")
        .WithImage("mssql/azure-sql-db-server", "latest")
        .WithDataVolume()
        .WithLifetime(ContainerLifetime.Persistent);

    // IPv4: Docker publishes on 127.0.0.1, and "localhost" makes SqlClient wait on ::1 first
    var server = ReferenceExpression.Create($"{sql.Resource.PrimaryEndpoint.Property(EndpointProperty.IPV4Host)},{sql.Resource.PrimaryEndpoint.Property(EndpointProperty.Port)}");

    // Creates the database when it is missing (restoring the committed CI repository) and updates
    // it when it is behind the application
    var databaseInit = builder.AddExecutable("database-init", "pwsh", repositoryRoot)
        .WithArgs(context =>
        {
            context.Args.Add("-NoProfile");
            context.Args.Add("-File");
            context.Args.Add(Path.Combine("scripts", "Initialize-Database.ps1"));
            context.Args.Add("-IfNotReady");
            context.Args.Add("-SaveTo");
            context.Args.Add("Salt");
            context.Args.Add("-ServerName");
            context.Args.Add(server);
            context.Args.Add("-DatabaseName");
            context.Args.Add(databaseName);
            context.Args.Add("-Username");
            context.Args.Add("sa");

            // Optional license file path from the environment or AppHost configuration
            if (builder.Configuration["XPERIENCE_LICENSE_FILE"] is { Length: > 0 } licenseFile)
            {
                context.Args.Add("-LicenseFile");
                context.Args.Add(licenseFile);
            }
        })
        // Secrets as environment variables: resource arguments are shown in logs and the dashboard
        .WithEnvironment("XPERIENCE_SQL_PASSWORD", sql.Resource.PasswordParameter)
        .WaitFor(sql);

    dancingGoat
        .WithEnvironment("ConnectionStrings__CMSConnectionString", ReferenceExpression.Create(
            $"Data Source={server};Initial Catalog={databaseName};User ID=sa;Password={sql.Resource.PasswordParameter};TrustServerCertificate=True;Encrypt=False"))
        .WaitForCompletion(databaseInit);
}

// External system simulator for webhook tests (examples/WebhookReceiver): records and verifies outgoing
// webhooks, and signs and sends incoming ones. Its fixed port comes from its launchSettings.json, which the
// e2e tests also read. DancingGoat does not need it to start, so no WaitFor.
builder.AddDotnetProject("webhook-receiver", Path.Combine(repositoryRoot, "examples", "WebhookReceiver", "WebhookReceiver.csproj"))
    .WithHttpHealthCheck("/health");

var webhooksTransport = builder.Configuration.GetValue("Webhooks:Transport", "AzureStorageQueue");
dancingGoat.WithEnvironment("KenticoLabsWebhooks__Transport", webhooksTransport);

// Simulates a database restored into another environment (disabled-on-restore tests, tests/e2e/environment):
// "Webhooks:EnvironmentName" overrides KenticoLabsWebhooks:EnvironmentName (default: the host environment, Development),
// "Webhooks:SecretEncryptionKey" sets another encryption key, so stored secrets can't be decrypted.
if (builder.Configuration["Webhooks:EnvironmentName"] is { Length: > 0 } webhooksEnvironment)
{
    dancingGoat.WithEnvironment("KenticoLabsWebhooks__EnvironmentName", webhooksEnvironment);
}
if (builder.Configuration["Webhooks:SecretEncryptionKey"] is { Length: > 0 } webhooksSecretKey)
{
    dancingGoat.WithEnvironment("KenticoLabsWebhooks__SecretEncryptionKey", webhooksSecretKey);
}

if (string.Equals(webhooksTransport, "AzureStorageQueue", StringComparison.OrdinalIgnoreCase))
{
    // Fixed host ports, off Azurite's defaults (10000-10002) so a machine-wide Azurite can keep those
    const int azuriteBlobPort = 10100;
    const int azuriteQueuePort = 10101;
    const int azuriteTablePort = 10102;
    // Azurite's well-known development account and key (public, not a secret)
    const string azuriteAccount = "devstoreaccount1";
    const string azuriteKey = "Eby8vdM02xNOcqFlqUwJPLlmEtlCDXJ1OUzFT50uSRZ6IFsuFq2UVErCz4I6tq/K1SZFPTOtr/KBHBeksoGMGw==";

    var storage = builder.AddAzureStorage("storage")
        .RunAsEmulator(azurite => azurite
            .WithBlobPort(azuriteBlobPort)
            .WithQueuePort(azuriteQueuePort)
            .WithTablePort(azuriteTablePort));

    // The keys AccountInfo.CurrentAccount (Kentico.Xperience.AzureStorage) reads; endpoints include the
    // account name, Azurite's path-style URLs. IPv4: Docker publishes on 127.0.0.1.
    string blobEndpoint = $"http://127.0.0.1:{azuriteBlobPort}/{azuriteAccount}";
    string queueEndpoint = $"http://127.0.0.1:{azuriteQueuePort}/{azuriteAccount}";

    dancingGoat
        .WithEnvironment("CMSAzureAccountName", azuriteAccount)
        .WithEnvironment("CMSAzureSharedKey", azuriteKey)
        .WithEnvironment("CMSAzureBlobEndPoint", blobEndpoint)
        .WithEnvironment("CMSAzureQueueEndPoint", queueEndpoint)
        .WaitFor(storage);
}
else if (!string.Equals(webhooksTransport, "Database", StringComparison.OrdinalIgnoreCase))
{
    throw new InvalidOperationException($"Webhooks:Transport must be AzureStorageQueue or Database, not '{webhooksTransport}'.");
}

// Admin client webpack dev server (DancingGoat's Development settings use Proxy mode). Its port and
// scheme are the Proxy entry's in DancingGoat's appsettings.Development.json: "Port" (webpack.config.js
// devServer.port matches) and "UseSSL" (true: HTTPS with the ASP.NET Core dev certificate, through
// ADMIN_CLIENT_HTTPS; needed when DancingGoat runs over HTTPS).
var adminClientSettings = new ConfigurationBuilder()
    .AddJsonFile(Path.Combine(repositoryRoot, "examples", "DancingGoat", "appsettings.Development.json"))
    .Build()
    .GetSection("CMSAdminClientModuleSettings").GetChildren().Single();
var adminClientPort = adminClientSettings.GetValue<int>("Port");
var adminClientHttps = adminClientSettings.GetValue<bool>("UseSSL");

var adminClient = builder.AddJavaScriptApp("admin-client", Path.Combine(repositoryRoot, "src", "Kentico.Xperience.Labs.Webhooks.Admin", "Client"), "start")
    .WithNpm(install: true)
    .WithEnvironment("ADMIN_CLIENT_HTTPS", adminClientHttps ? "true" : "false");

// webpack-dev-server owns the port, so no Aspire proxy. It serves /entry.js once the bundle is built.
// The HTTPS health check needs the trusted dev certificate (dotnet dev-certs https --trust).
adminClient = adminClientHttps
    ? adminClient.WithHttpsEndpoint(port: adminClientPort, isProxied: false).WithHttpHealthCheck("/entry.js", endpointName: "https")
    : adminClient.WithHttpEndpoint(port: adminClientPort, isProxied: false).WithHttpHealthCheck("/entry.js");

// Admin pages that load the client bundle fail until the dev server serves it
dancingGoat.WaitFor(adminClient);

builder.Build().Run();
