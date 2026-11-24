# Usage Guide

## Installation

Add the package to your Xperience by Kentico application:

```powershell
dotnet add package Kentico.Xperience.Labs.Webhooks.Admin
```

`Kentico.Xperience.Labs.Webhooks.Admin` adds the administration UI and depends on the core package, `Kentico.Xperience.Labs.Webhooks`.

## Registration

Register the services in `Program.cs`:

```csharp
using Kentico.Xperience.Labs.Webhooks;

builder.Services.AddWebhooks();
```

The administration adds the **Webhooks (Labs)** application.
