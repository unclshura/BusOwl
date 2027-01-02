using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.StaticFiles;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using BusOwl.Contracts;
using BusOwl.Api.Services;
using BusOwl.Domain;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();
builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService("BusOwl.Api"))
    .WithMetrics(metrics => metrics
        .AddAspNetCoreInstrumentation()
        .AddMeter(BusOwlMetrics.MeterName)
        .AddProcessInstrumentation()
        .AddRuntimeInstrumentation()
        .AddPrometheusExporter());
builder.Services.AddMemoryCache();
builder.Services.AddCors(options =>
    options.AddPolicy("BlazorDevelopment", policy =>
        policy.WithOrigins("https://localhost:7136", "http://localhost:5262")
            .AllowAnyHeader()
            .AllowAnyMethod()
            .WithExposedHeaders("ETag")));
builder.Services.AddHttpClient(BodsSiriClient.HttpClientName, client =>
    {
        client.BaseAddress = new Uri("https://data.bus-data.dft.gov.uk/");
        client.Timeout = TimeSpan.FromSeconds(30);
    })
    .RemoveAllLoggers();
builder.Services.AddHttpClient<IRouteCatalogClient, TflRouteCatalogClient>(client =>
    {
        client.BaseAddress = new Uri("https://api.tfl.gov.uk/");
        client.Timeout = TimeSpan.FromSeconds(10);
    })
    .RemoveAllLoggers();
builder.Services.AddHttpClient<IStopCatalogClient, TflStopCatalogClient>(client =>
    {
        client.BaseAddress = new Uri("https://api.tfl.gov.uk/");
        client.Timeout = TimeSpan.FromSeconds(10);
    })
    .RemoveAllLoggers();
builder.Services.AddHttpClient<IStopArrivalClient, TflStopArrivalClient>(client =>
    {
        client.BaseAddress = new Uri("https://api.tfl.gov.uk/");
        client.Timeout = TimeSpan.FromSeconds(10);
    })
    .RemoveAllLoggers();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<BusOwlMetrics>();
builder.Services.AddSingleton<IBodsVehicleFeedClient, BodsSiriClient>();
builder.Services.AddSingleton<ILiveVehicleService, BodsLiveVehicleService>();
builder.Services.AddScoped<IHomeRouteService, HomeRouteService>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

if (!app.Environment.IsEnvironment("Testing"))
{
    app.UseHttpsRedirection();
}

if (app.Environment.IsDevelopment())
{
    app.UseCors("BlazorDevelopment");
}

app.MapGet(
    "/api/routes",
    async (
        string? query,
        IRouteCatalogClient routeCatalog,
        CancellationToken cancellationToken) =>
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return Results.Ok(Array.Empty<RouteSearchResultDto>());
        }

        var normalizedQuery = query.Trim();
        if (normalizedQuery.StartsWith("route ", StringComparison.OrdinalIgnoreCase))
        {
            normalizedQuery = normalizedQuery[6..].Trim();
        }

        if (normalizedQuery.Length is 0 or > 100)
        {
            return Results.BadRequest();
        }

        return Results.Ok(await routeCatalog.SearchAsync(normalizedQuery, cancellationToken));
    });

app.MapGet(
    "/api/routes/{routeId}",
    async (
        string routeId,
        IRouteCatalogClient routeCatalog,
        CancellationToken cancellationToken) =>
    {
        if (!TflRouteCatalogClient.IsValidRouteId(routeId))
        {
            return Results.BadRequest();
        }

        var route = await routeCatalog.GetRouteAsync(routeId, cancellationToken);
        return route is null ? Results.NotFound() : Results.Ok(route);
    });

app.MapGet(
    "/api/vehicles/{routeId}/{variantId}",
    async (
        string routeId,
        string variantId,
        HttpContext httpContext,
        IRouteCatalogClient routeCatalog,
        ILiveVehicleService liveVehicleService,
        CancellationToken cancellationToken) =>
    {
        if (!TflRouteCatalogClient.IsValidRouteId(routeId))
        {
            return Results.BadRequest();
        }

        if (variantId is not ("inbound" or "outbound"))
        {
            return Results.BadRequest();
        }

        var route = await routeCatalog.GetRouteAsync(routeId, cancellationToken);
        if (route is null ||
            !route.Variants.Any(variant =>
                string.Equals(variant.VariantId, variantId, StringComparison.OrdinalIgnoreCase)))
        {
            return Results.NotFound();
        }

        var feed = await liveVehicleService.GetVehiclesForRouteAsync(
            route,
            variantId,
            cancellationToken);
        var etagBytes = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(feed));
        var etag = $"\"{Convert.ToHexString(etagBytes)}\"";
        httpContext.Response.Headers.ETag = etag;
        httpContext.Response.Headers.CacheControl = "no-cache";

        if (string.Equals(
                httpContext.Request.Headers.IfNoneMatch.ToString(),
                etag,
                StringComparison.Ordinal))
        {
            return Results.StatusCode(StatusCodes.Status304NotModified);
        }

        return Results.Ok(feed);
    });

app.MapGet(
    "/api/stops",
    async (
        double? lat,
        double? lon,
        int? radius,
        IStopCatalogClient stopCatalog,
        CancellationToken cancellationToken) =>
    {
        if (lat is not { } latitude ||
            lon is not { } longitude ||
            radius is not { } radiusMeters ||
            !HomeAreaRules.IsValidCoordinate(latitude, longitude) ||
            !HomeAreaRules.IsValidHomeRadius(radiusMeters))
        {
            return Results.BadRequest();
        }

        var stops = await stopCatalog.SearchStopsAsync(
            latitude,
            longitude,
            radiusMeters,
            cancellationToken);
        return Results.Ok(new StopSearchResponseDto(
            latitude,
            longitude,
            radiusMeters,
            stops));
    });

app.MapGet(
    "/api/stops/{stopId}/arrivals",
    async (
        string stopId,
        IStopArrivalClient stopArrivalClient,
        CancellationToken cancellationToken) =>
    {
        if (string.IsNullOrWhiteSpace(stopId) || stopId.Length > 40)
        {
            return Results.BadRequest();
        }

        return Results.Ok(await stopArrivalClient.GetArrivalsAsync(stopId, cancellationToken));
    });

app.MapGet(
    "/api/home",
    async (
        double? lat,
        double? lon,
        int? radius,
        double? homeLat,
        double? homeLon,
        int? homeRadius,
        IHomeRouteService homeRouteService,
        CancellationToken cancellationToken) =>
    {
        var currentRadius = radius ?? HomeAreaRules.DefaultCurrentRadiusMeters;
        if (lat is not { } latitude ||
            lon is not { } longitude ||
            homeLat is not { } homeLatitude ||
            homeLon is not { } homeLongitude ||
            homeRadius is not { } homeRadiusMeters ||
            !HomeAreaRules.IsValidCoordinate(latitude, longitude) ||
            !HomeAreaRules.IsValidCoordinate(homeLatitude, homeLongitude) ||
            !HomeAreaRules.IsValidCurrentRadius(currentRadius) ||
            !HomeAreaRules.IsValidHomeRadius(homeRadiusMeters))
        {
            return Results.BadRequest();
        }

        var view = await homeRouteService.GetHomeViewAsync(
            new HomeViewRequest(
                latitude,
                longitude,
                currentRadius,
                homeLatitude,
                homeLongitude,
                homeRadiusMeters),
            cancellationToken);
        return Results.Ok(view);
    });

app.UseDefaultFiles();
var contentTypes = new FileExtensionContentTypeProvider();
contentTypes.Mappings[".mjs"] = "text/javascript";
contentTypes.Mappings[".dat"] = "application/octet-stream";
app.UseStaticFiles(new StaticFileOptions { ContentTypeProvider = contentTypes });
app.MapHealthChecks("/health/live");
app.MapHealthChecks("/health/ready");
app.MapPrometheusScrapingEndpoint("/metrics");
app.MapFallbackToFile("index.html");
app.Run();

public partial class Program;
