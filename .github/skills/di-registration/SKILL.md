---
name: di-registration
description: >-
  Use when adding or changing dependency-injection registrations, service
  lifetimes, hosted services, typed HttpClients, or conditional providers.
---

# DI Registration

**When to use**: Adding new services or modifying service lifetimes.

### Pattern
```csharp
// Program.cs registration pattern:

// Singleton services
builder.Services.AddSingleton<VotingService>();
builder.Services.AddSingleton<IImageQueueService, ImageQueueService>();

// Scoped services (request or interactive-server circuit scope)
builder.Services.AddScoped<IAlbumService, AlbumService>();
builder.Services.AddScoped<IPubLocatorService, CachedMeshPubLocatorService>();

// Hosted services (background)
builder.Services.AddHostedService<ImageQueueServiceStartup>();
builder.Services.AddHostedService<PubLoaderBackgroundService>();

// Typed HttpClient with provider-specific configuration
builder.Services.AddHttpClient<FoodHygieneService>(client =>
{
	client.BaseAddress = new Uri("https://api.ratings.food.gov.uk/");
	client.Timeout = TimeSpan.FromSeconds(30);
});

// Typed HttpClient with an interface
builder.Services.AddHttpClient<IRawPubLocatorService, OverpassPubService>();
```

### Key Points
- Register `HttpClient`-dependent services with `AddHttpClient<T>()` (or its typed interface overload) and keep their timeout/base-address configuration aligned with the provider.
- `IRoutePlanner` is selected from `RoutePlannerProvider`; the default is `RoutePlannerOsrm`.
- Follow the existing service lifetime in `Program.cs` and inspect constructor dependencies before choosing a lifetime.
- MongoDB registration is centralized in `AddMongoDb`; update that extension rather than adding parallel client/database registrations.
