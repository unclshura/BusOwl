using System.Net;
using BusOwl.Api.Services;
using BusOwl.Contracts;
using BusOwl.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace BusOwl.Api.Tests;

[TestClass]
public sealed class HealthEndpointTests
{
    [TestMethod]
    public async Task HealthEndpointsReturnSuccess()
    {
        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => builder.UseEnvironment("Development"));
        using var client = factory.CreateClient();

        using var live = await client.GetAsync("/health/live");
        using var ready = await client.GetAsync("/health/ready");

        Assert.AreEqual(HttpStatusCode.OK, live.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, ready.StatusCode);
    }

    [TestMethod]
    public async Task MetricsEndpointExposesProcessAndRuntimeMetrics()
    {
        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => builder.UseEnvironment("Testing"));
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/metrics");
        var body = await response.Content.ReadAsStringAsync();

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        StringAssert.Contains(body, "process_cpu_time_seconds_total");
        StringAssert.Contains(body, "process_memory_usage_bytes");
        StringAssert.Contains(body, "dotnet_gc_collections_total");
        StringAssert.Contains(body, "dotnet_thread_pool_thread_count");
    }

    [TestMethod]
    public async Task MetricsEndpointExposesCustomAndHttpServerMetrics()
    {
        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => builder.UseEnvironment("Testing"));
        using var client = factory.CreateClient();
        var metrics = factory.Services.GetRequiredService<BusOwlMetrics>();
        var fetchedAt = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
        metrics.RecordBodsFeedRefresh(BusOwlMetrics.OutcomeSuccess, TimeSpan.FromMilliseconds(150));
        metrics.RecordBodsFeedRefreshSuccess(fetchedAt, receivedPositions: 12, cachedPositions: 10);
        metrics.RecordBodsVariantUnresolved();
        metrics.RecordTflCacheLookup(BusOwlMetrics.TflRouteSearchOperation, cacheHit: false);
        metrics.RecordTflRequest(
            BusOwlMetrics.TflRouteSearchOperation,
            BusOwlMetrics.OutcomeSuccess,
            TimeSpan.FromMilliseconds(50));
        metrics.RecordHomeRequest(
            BusOwlMetrics.HomeOutcomeOk,
            TimeSpan.FromMilliseconds(75),
            matchedRoutes: 2);
        metrics.RecordHomeRouteFetchFailure();

        using var health = await client.GetAsync("/health/live");
        Assert.AreEqual(HttpStatusCode.OK, health.StatusCode);
        using var response = await client.GetAsync("/metrics");
        var body = await response.Content.ReadAsStringAsync();

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        StringAssert.Contains(body, "http_server_request_duration_seconds_count");
        StringAssert.Contains(body, "busowl_bods_feed_refresh_total");
        StringAssert.Contains(body, "busowl_bods_feed_refresh_duration_seconds_count");
        StringAssert.Contains(body, "busowl_bods_feed_last_success_timestamp_seconds");
        StringAssert.Contains(body, "busowl_bods_feed_positions_received_count");
        StringAssert.Contains(body, "busowl_bods_feed_positions_cached");
        StringAssert.Contains(body, "busowl_bods_vehicle_variant_unresolved_total");
        StringAssert.Contains(body, "busowl_tfl_request_total");
        StringAssert.Contains(body, "busowl_tfl_request_duration_seconds_count");
        StringAssert.Contains(body, "busowl_tfl_cache_lookup_total");
        StringAssert.Contains(body, "busowl_home_request_total");
        StringAssert.Contains(body, "busowl_home_request_duration_seconds_count");
        StringAssert.Contains(body, "busowl_home_matched_routes_count");
        StringAssert.Contains(body, "busowl_home_route_fetch_failures_total");
    }

    [TestMethod]
    public async Task VehicleEndpointReturnsNotModifiedForMatchingEntityTag()
    {
        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Testing");
                builder.ConfigureTestServices(services =>
                {
                    services.RemoveAll<IRouteCatalogClient>();
                    services.AddSingleton<IRouteCatalogClient>(new StubRouteCatalogClient());
                    services.RemoveAll<ILiveVehicleService>();
                    services.AddSingleton<ILiveVehicleService>(new StubLiveVehicleService());
                });
            });
        using var client = factory.CreateClient();

        using var firstResponse = await client.GetAsync("/api/vehicles/42/inbound");
        var firstBody = await firstResponse.Content.ReadAsStringAsync();
        Assert.AreEqual(HttpStatusCode.OK, firstResponse.StatusCode);
        Assert.IsNotNull(firstResponse.Headers.ETag);
        StringAssert.Contains(firstBody, "\"variantId\":\"inbound\"");
        StringAssert.Contains(firstBody, "\"variantId\":\"outbound\"");

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/vehicles/42/inbound");
        request.Headers.IfNoneMatch.Add(firstResponse.Headers.ETag);
        using var secondResponse = await client.SendAsync(request);

        Assert.AreEqual(HttpStatusCode.NotModified, secondResponse.StatusCode);

        using var anotherRouteResponse = await client.GetAsync("/api/vehicles/17/inbound");
        Assert.AreEqual(HttpStatusCode.OK, anotherRouteResponse.StatusCode);
    }

    [TestMethod]
    public async Task StopEndpointReturnsStopsAndRejectsInvalidParameters()
    {
        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Testing");
                builder.ConfigureTestServices(services =>
                {
                    services.RemoveAll<IStopCatalogClient>();
                    services.AddSingleton<IStopCatalogClient>(new StubStopCatalogClient());
                });
            });
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/stops?lat=51.5&lon=0&radius=100");
        var body = await response.Content.ReadAsStringAsync();
        using var invalid = await client.GetAsync("/api/stops?lat=91&lon=0&radius=100");

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        StringAssert.Contains(body, "\"stopId\":\"STOP-1\"");
        StringAssert.Contains(body, "\"radiusMeters\":100");
        Assert.AreEqual(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    [TestMethod]
    public async Task StopArrivalsEndpointReturnsPredictionsAndRejectsInvalidStopIds()
    {
        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Testing");
                builder.ConfigureTestServices(services =>
                {
                    services.RemoveAll<IStopArrivalClient>();
                    services.AddSingleton<IStopArrivalClient>(new StubStopArrivalClient());
                });
            });
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/stops/STOP-1/arrivals");
        var body = await response.Content.ReadAsStringAsync();
        using var invalid = await client.GetAsync($"/api/stops/{new string('x', 41)}/arrivals");

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        StringAssert.Contains(body, "\"routeId\":\"42\"");
        StringAssert.Contains(body, "\"direction\":\"inbound\"");
        Assert.AreEqual(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    [TestMethod]
    public async Task HomeEndpointReturnsHomeViewAndRejectsInvalidParameters()
    {
        var stub = new StubHomeRouteService();
        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Testing");
                builder.ConfigureTestServices(services =>
                {
                    services.RemoveAll<IHomeRouteService>();
                    services.AddSingleton<IHomeRouteService>(stub);
                });
            });
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(
            "/api/home?lat=51.5&lon=0&homeLat=51.51&homeLon=0&homeRadius=250");
        using var invalid = await client.GetAsync(
            "/api/home?lat=51.5&lon=0&homeLat=51.51&homeLon=0&homeRadius=1001");

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.IsNotNull(stub.Request);
        Assert.AreEqual(100, stub.Request.CurrentRadiusMeters);
        Assert.AreEqual(250, stub.Request.HomeRadiusMeters);
        Assert.AreEqual(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.AreEqual(1, stub.CallCount);
    }

    private sealed class StubStopCatalogClient : IStopCatalogClient
    {
        public Task<IReadOnlyList<BusStopDto>> SearchStopsAsync(
            double latitude,
            double longitude,
            int radiusMeters,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<BusStopDto>>(
            [
                new BusStopDto(
                    "STOP-1",
                    "Central",
                    latitude,
                    longitude,
                    12.5,
                    ["42"])
            ]);
    }

    private sealed class StubStopArrivalClient : IStopArrivalClient
    {
        public Task<IReadOnlyList<StopArrivalDto>> GetArrivalsAsync(
            string stopId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<StopArrivalDto>>(
            [
                new StopArrivalDto(
                    "42",
                    "42",
                    "East Dulwich",
                    "inbound",
                    new DateTimeOffset(2026, 12, 20, 12, 5, 0, TimeSpan.Zero),
                    60)
            ]);
    }

    private sealed class StubHomeRouteService : IHomeRouteService
    {
        public HomeViewRequest? Request { get; private set; }

        public int CallCount { get; private set; }

        public Task<HomeViewDto> GetHomeViewAsync(
            HomeViewRequest request,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            Request = request;
            return Task.FromResult(new HomeViewDto(
                request.CurrentLatitude,
                request.CurrentLongitude,
                request.CurrentRadiusMeters,
                request.HomeLatitude,
                request.HomeLongitude,
                request.HomeRadiusMeters,
                [],
                [],
                [],
                [],
                [],
                null,
                true,
                "No buses are currently heading towards home on the matched routes."));
        }
    }

    private sealed class StubRouteCatalogClient : IRouteCatalogClient
    {
        public Task<IReadOnlyList<RouteSearchResultDto>> SearchAsync(
            string query,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<RouteSearchResultDto>>([]);

        public Task<RouteDetailsDto?> GetRouteAsync(
            string routeId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<RouteDetailsDto?>(new RouteDetailsDto(
                routeId,
                routeId,
                [
                    CreateVariant(routeId, "inbound", "Inbound terminal"),
                    CreateVariant(routeId, "outbound", "Outbound terminal")
                ]));

        private static RouteVariantDto CreateVariant(
            string routeId,
            string variantId,
            string destination) =>
            new(
                routeId,
                variantId,
                variantId,
                destination,
                [
                    new RouteStopDto("origin", "Origin", 1, 51.4, 0.02),
                    new RouteStopDto($"{routeId}-{variantId}", destination, 2, 51.41, 0.03)
                ],
                []);
    }

    private sealed class StubLiveVehicleService : ILiveVehicleService
    {
        public Task<LiveVehicleFeedDto> GetVehiclesAsync(
            RouteDetailsDto route,
            string variantId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new LiveVehicleFeedDto(
                new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero),
                true,
                null,
                []));

        public Task<LiveVehicleFeedDto> GetVehiclesForRouteAsync(
            RouteDetailsDto route,
            string selectedVariantId,
            CancellationToken cancellationToken = default)
        {
            var fetchedAt = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
            var otherVariantId = route.Variants
                .First(variant => !string.Equals(
                    variant.VariantId,
                    selectedVariantId,
                    StringComparison.OrdinalIgnoreCase))
                .VariantId;
            return Task.FromResult(new LiveVehicleFeedDto(
                fetchedAt,
                true,
                null,
                [
                    new LiveVehicleDto(
                        "IN-1",
                        route.RouteId,
                        selectedVariantId,
                        "Inbound terminal",
                        "TRIP-1",
                        51.4,
                        0.02,
                        0,
                        fetchedAt,
                        false),
                    new LiveVehicleDto(
                        "OUT-1",
                        route.RouteId,
                        otherVariantId,
                        "Outbound terminal",
                        "TRIP-2",
                        51.41,
                        0.03,
                        180,
                        fetchedAt,
                        false)
                ]));
        }
    }

}
