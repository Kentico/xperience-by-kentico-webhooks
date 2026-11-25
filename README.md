# Xperience by Kentico Labs: Webhooks

[![Kentico Labs](https://img.shields.io/badge/Kentico_Labs-grey?labelColor=orange&logo=data:image/svg+xml;base64,PHN2ZyBjbGFzcz0ic3ZnLWljb24iIHN0eWxlPSJ3aWR0aDogMWVtOyBoZWlnaHQ6IDFlbTt2ZXJ0aWNhbC1hbGlnbjogbWlkZGxlO2ZpbGw6IGN1cnJlbnRDb2xvcjtvdmVyZmxvdzogaGlkZGVuOyIgdmlld0JveD0iMCAwIDEwMjQgMTAyNCIgdmVyc2lvbj0iMS4xIiB4bWxucz0iaHR0cDovL3d3dy53My5vcmcvMjAwMC9zdmciPjxwYXRoIGQ9Ik05NTYuMjg4IDgwNC40OEw2NDAgMjc3LjQ0VjY0aDMyYzE3LjYgMCAzMi0xNC40IDMyLTMycy0xNC40LTMyLTMyLTMyaC0zMjBjLTE3LjYgMC0zMiAxNC40LTMyIDMyczE0LjQgMzIgMzIgMzJIMzg0djIxMy40NEw2Ny43MTIgODA0LjQ4Qy00LjczNiA5MjUuMTg0IDUxLjIgMTAyNCAxOTIgMTAyNGg2NDBjMTQwLjggMCAxOTYuNzM2LTk4Ljc1MiAxMjQuMjg4LTIxOS41MnpNMjQxLjAyNCA2NDBMNDQ4IDI5NS4wNFY2NGgxMjh2MjMxLjA0TDc4Mi45NzYgNjQwSDI0MS4wMjR6IiAgLz48L3N2Zz4=)](https://github.com/Kentico/.github/blob/main/SUPPORT.md#labs-limited-support) [![CI: Build and Test](https://github.com/Kentico/xperience-by-kentico-webhooks/actions/workflows/ci.yml/badge.svg)](https://github.com/Kentico/xperience-by-kentico-webhooks/actions/workflows/ci.yml)

## Description

Sends and receives webhooks between Xperience by Kentico and external systems, configured by administrators in the **Webhooks (Labs)** application and extended by developers with C# processors and transformers. It works in SaaS and self-hosted deployments, with no external service such as Zapier.

- **Outgoing webhooks**: object, content item, page, form submission, workflow step, and custom events become signed [Standard Webhooks](https://www.standardwebhooks.com/) requests. Filters by content type, channel, workspace, object type, and form; strict per-webhook order (or per source object); retries with backoff; batching; a webhook that keeps failing is **Blocked** until an administrator replays or skips the delivery, and selected users get a "Webhook blocked" email.
- **Incoming webhooks**: one endpoint URL per webhook (`/webhooks/in/{guid}`), Standard Webhooks signatures or API keys, optional IP allowlist, rate and size limits, duplicate detection, queued (default) or inline processing by a registered processor.
- **Transports**: Azure Storage Queues (automatic in SaaS) or a database table; your own queue through `IWebhookOutbox` / `IWebhookInbox`.
- **Operations**: dashboard (calls and failures over time, Blocked webhooks, queue and dead-letter counts, transport in use), call log with redacted request and response, replay and skip, test console (ping, sample events, signature and `curl` for incoming endpoints), secret rotation with two valid secrets during the window, change history, and a maintenance scheduled task (retention, stalled deliveries).
- **Environments**: secrets per webhook (shown once, encrypted or hashed, never in CI/CD files); definitions restored into another environment start disabled there.

Limitations: this is a Kentico Labs project. Events still in the in-memory buffer (about one second) are lost if the process crashes; delivery is at least once, so receivers must deduplicate on `webhook-id`; rate limits are per instance; multi-instance behavior is not covered by automated tests. See [Limits](./docs/Usage-Guide.md#limits) and [Known issues](./docs/Usage-Guide.md#known-issues).

## Requirements

### Library Version Matrix

| Xperience Version | Library Version |
| ----------------- | --------------- |
| >= 31.10.3        | 1.0.0           |

### Dependencies

- [ASP.NET Core 10.0](https://dotnet.microsoft.com/en-us/download)
- [Xperience by Kentico](https://docs.kentico.com)

## Package Installation

Add the package to your application using the .NET CLI. It holds the whole library: administration, runtime services, and data model.

```powershell
dotnet add package Kentico.Xperience.Labs.Webhooks.Admin
```

## Quick Start

1. Install the NuGet package (see [Package Installation](#package-installation)).
1. Register the services and map the incoming endpoint in `Program.cs`:

   ```csharp
   using Kentico.Xperience.Labs.Webhooks.Admin;

   builder.Services.AddKenticoLabsWebhooks();
   // ...
   app.UseKentico();
   app.MapKenticoLabsWebhooks();
   app.Kentico().MapRoutes();
   ```

1. Set `KenticoLabsWebhooks:SecretEncryptionKey` (required, 32+ characters; startup fails without it): a different random key per environment, kept out of source control. See [Encryption key](./docs/Usage-Guide.md#encryption-key).
1. Open **Development** → **Webhooks (Labs)** in the administration, create a webhook, and generate its secret on the **Authentication** tab.

## Screenshots

Dashboard: calls and failures over time, Blocked webhooks, queues, and the transport in use:

![Dashboard](./images/screenshots/admin-dashboard.png)

Call detail with the redacted request and the response; replay or skip the delivery:

![Call log detail](./images/screenshots/admin-call-detail.png)

Test console: send a ping to an outgoing target, see what an incoming endpoint expects:

![Test console](./images/screenshots/admin-test-console.png)

Outgoing webhooks, with their target, events, status, and last delivery:
![Outgoing webhooks listing](./images/screenshots/admin-outgoing-list.png)

Outgoing webhook tabs: General and Filters (built-in and custom events, content type, channel, workspace, object type, and form filters):

![Outgoing webhook General tab](./images/screenshots/admin-outgoing-general.png)

![Outgoing webhook Filters tab](./images/screenshots/admin-outgoing-filters.png)

A generated signing secret is shown once, with a copy button; afterwards only its last characters:

![Signing secret shown once](./images/screenshots/admin-secret-once.png)

Incoming webhooks, with their processor, authentication, status, and last call:

![Incoming webhooks listing](./images/screenshots/admin-incoming-list.png)

Incoming webhook with the endpoint URL the external system calls:

![Incoming webhook General tab](./images/screenshots/admin-incoming-general.png)

Change history of a webhook (user, action, changed fields; secrets only as changed):

![Change history](./images/screenshots/admin-change-history.png)

## Full Instructions

View the [Usage Guide](./docs/Usage-Guide.md) for more detailed instructions, and [How It Works](./docs/How-It-Works.md) for diagrams of the admin workflows, data flow, queues, and data model.

## Contributing

To see the guidelines for Contributing to Kentico open source software, please see [Kentico's `CONTRIBUTING.md`](https://github.com/Kentico/.github/blob/main/CONTRIBUTING.md) for more information and follow the [Kentico's `CODE_OF_CONDUCT`](https://github.com/Kentico/.github/blob/main/CODE_OF_CONDUCT.md).

Instructions and technical details for contributing to **this** project can be found in [Contributing Setup](./docs/Contributing-Setup.md).

## License

Distributed under the MIT License. See [`LICENSE.md`](./LICENSE.md) for more information.

## Support

[![Kentico Labs](https://img.shields.io/badge/Kentico_Labs-grey?labelColor=orange&logo=data:image/svg+xml;base64,PHN2ZyBjbGFzcz0ic3ZnLWljb24iIHN0eWxlPSJ3aWR0aDogMWVtOyBoZWlnaHQ6IDFlbTt2ZXJ0aWNhbC1hbGlnbjogbWlkZGxlO2ZpbGw6IGN1cnJlbnRDb2xvcjtvdmVyZmxvdzogaGlkZGVuOyIgdmlld0JveD0iMCAwIDEwMjQgMTAyNCIgdmVyc2lvbj0iMS4xIiB4bWxucz0iaHR0cDovL3d3dy53My5vcmcvMjAwMC9zdmciPjxwYXRoIGQ9Ik05NTYuMjg4IDgwNC40OEw2NDAgMjc3LjQ0VjY0aDMyYzE3LjYgMCAzMi0xNC40IDMyLTMycy0xNC40LTMyLTMyLTMyaC0zMjBjLTE3LjYgMC0zMiAxNC40LTMyIDMyczE0LjQgMzIgMzIgMzJIMzg0djIxMy40NEw2Ny43MTIgODA0LjQ4Qy00LjczNiA5MjUuMTg0IDUxLjIgMTAyNCAxOTIgMTAyNGg2NDBjMTQwLjggMCAxOTYuNzM2LTk4Ljc1MiAxMjQuMjg4LTIxOS41MnpNMjQxLjAyNCA2NDBMNDQ4IDI5NS4wNFY2NGgxMjh2MjMxLjA0TDc4Mi45NzYgNjQwSDI0MS4wMjR6IiAgLz48L3N2Zz4=)](https://github.com/Kentico/.github/blob/main/SUPPORT.md#labs-limited-support)

This project has **Kentico Labs limited support**.

See [`SUPPORT.md`](https://github.com/Kentico/.github/blob/main/SUPPORT.md#labs-limited-support) for more information.

For any security issues see [`SECURITY.md`](https://github.com/Kentico/.github/blob/main/SECURITY.md).
