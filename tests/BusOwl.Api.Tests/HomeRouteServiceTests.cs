using BusOwl.Api.Services;
using BusOwl.Contracts;
using BusOwl.Domain;
using Microsoft.Extensions.Logging.Abstractions;

namespace BusOwl.Api.Tests;

[TestClass]
public sealed class HomeRouteServiceTests
{
    private static readonly HomeViewRequest Request = new(
        51.5,
        0,
        100,
        51.51,
        0,
        250);
    private static readonly string[] ExpectedMatchedRouteIds = ["17", "42"];

    [TestMethod]
    public async Task GetHomeViewAsyncIncludesBusesInBothDirectionsOnMatchedRoutes()
    {
        var stopCatalog = new StubStopCatalogClient(
            new Dictionary<(double, double), IReadOnlyList<BusStopDto>>
            {
                [(51.5, 0)] = [Stop("CURRENT", "Current Stop", 51.5, 0, "42", "17")],
                [(51.51, 0)] = [Stop("HOME", "Home Stop", 51.51, 0, "42", "17", "99")]
            });
        var routes = new Dictionary<string, RouteDetailsDto>
        {
            ["42"] = Route(
                "42",
                Variant(
                    "42",
                    "inbound",
                    "North Terminal",
                    RouteStop("ORIGIN", "Origin", 51.49, 0, 1),
                    RouteStop("HOME", "Home Stop", 51.51, 0, 3),
                    RouteStop("BEYOND", "Beyond", 51.52, 0, 4)),
                Variant(
                    "42",
                    "outbound",
                    "South Terminal",
                    RouteStop("BEYOND", "Beyond", 51.52, 0, 1),
                    RouteStop("HOME", "Home Stop", 51.51, 0, 2),
                    RouteStop("ORIGIN", "Origin", 51.49, 0, 3))),
            ["17"] = Route(
                "17",
                Variant(
                    "17",
                    "inbound",
                    "Other Terminal",
                    RouteStop("ORIGIN", "Origin", 51.49, 0, 1)))
        };
        var vehicleService = new StubLiveVehicleService((route, variantId) =>
        {
            Assert.AreEqual("42", route.RouteId);
            return new LiveVehicleFeedDto(
                new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero),
                true,
                null,
                variantId == "inbound"
                    ? [
                        Vehicle("42", "inbound", "APPROACHING", 51.5001, 0),
                        Vehicle("42", "inbound", "BEYOND", 51.5199, 0),
                        Vehicle("42", "inbound", "NO-POSITION", null, null)
                    ]
                    : [
                        Vehicle("42", "outbound", "AWAY", 51.5101, 0),
                        Vehicle("42", "outbound", "PAST-ORIGIN", 51.4899, 0)
                    ]);
        });
        using var metrics = new BusOwlMetrics();
        var service = new HomeRouteService(
            stopCatalog,
            new StubRouteCatalogClient(routes),
            vehicleService,
            NullLogger<HomeRouteService>.Instance,
            metrics);

        var view = await service.GetHomeViewAsync(Request);

        CollectionAssert.AreEqual(ExpectedMatchedRouteIds, view.MatchedRouteIds.ToArray());
        Assert.AreEqual(1, view.Routes.Count);
        Assert.AreEqual("42", view.Routes[0].RouteId);
        Assert.AreEqual(2, view.Routes[0].Variants.Count);
        Assert.AreEqual(4, view.Vehicles.Count);
        Assert.AreEqual("APPROACHING", view.Vehicles[0].VehicleId);
        Assert.AreEqual("AWAY", view.Vehicles[1].VehicleId);
        Assert.AreEqual("BEYOND", view.Vehicles[2].VehicleId);
        Assert.IsTrue(view.IsVehicleFeedAvailable);
        Assert.IsNull(view.Message);
        Assert.AreEqual(new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero), view.FetchedAtUtc);
        Assert.AreEqual(2, vehicleService.CallCount);
    }

    [TestMethod]
    public async Task GetHomeViewAsyncReturnsEmptyViewWhenNoRoutesMatch()
    {
        var stopCatalog = new StubStopCatalogClient(
            new Dictionary<(double, double), IReadOnlyList<BusStopDto>>
            {
                [(51.5, 0)] = [Stop("CURRENT", "Current Stop", 51.5, 0, "42")],
                [(51.51, 0)] = [Stop("HOME", "Home Stop", 51.51, 0, "17")]
            });
        var vehicleService = new StubLiveVehicleService((_, _) =>
            throw new AssertFailedException("Vehicle feed should not be requested."));
        using var metrics = new BusOwlMetrics();
        var service = new HomeRouteService(
            stopCatalog,
            new StubRouteCatalogClient(new Dictionary<string, RouteDetailsDto>()),
            vehicleService,
            NullLogger<HomeRouteService>.Instance,
            metrics);

        var view = await service.GetHomeViewAsync(Request);

        Assert.AreEqual(0, view.MatchedRouteIds.Count);
        Assert.AreEqual(0, view.Routes.Count);
        Assert.AreEqual(0, view.Vehicles.Count);
        Assert.AreEqual("No bus routes connect your current area with your home stops.", view.Message);
        Assert.AreEqual(0, vehicleService.CallCount);
    }

    [TestMethod]
    public async Task GetHomeViewAsyncReportsUnavailableVehicleFeed()
    {
        var stopCatalog = new StubStopCatalogClient(
            new Dictionary<(double, double), IReadOnlyList<BusStopDto>>
            {
                [(51.5, 0)] = [Stop("CURRENT", "Current Stop", 51.5, 0, "42")],
                [(51.51, 0)] = [Stop("HOME", "Home Stop", 51.51, 0, "42")]
            });
        var routes = new Dictionary<string, RouteDetailsDto>
        {
            ["42"] = Route(
                "42",
                Variant(
                    "42",
                    "inbound",
                    "North Terminal",
                    RouteStop("HOME", "Home Stop", 51.51, 0, 1)))
        };
        var vehicleService = new StubLiveVehicleService((_, _) =>
            new LiveVehicleFeedDto(null, false, "Unavailable", []));
        using var metrics = new BusOwlMetrics();
        var service = new HomeRouteService(
            stopCatalog,
            new StubRouteCatalogClient(routes),
            vehicleService,
            NullLogger<HomeRouteService>.Instance,
            metrics);

        var view = await service.GetHomeViewAsync(Request);

        Assert.IsFalse(view.IsVehicleFeedAvailable);
        Assert.AreEqual(0, view.Vehicles.Count);
        Assert.AreEqual(
            "The live vehicle feed is temporarily unavailable; matched routes are shown without live buses.",
            view.Message);
    }

    [TestMethod]
    public async Task GetHomeViewAsyncRejectsInvalidRequest()
    {
        using var metrics = new BusOwlMetrics();
        var service = new HomeRouteService(
            new StubStopCatalogClient(new Dictionary<(double, double), IReadOnlyList<BusStopDto>>()),
            new StubRouteCatalogClient(new Dictionary<string, RouteDetailsDto>()),
            new StubLiveVehicleService((_, _) => throw new AssertFailedException()),
            NullLogger<HomeRouteService>.Instance,
            metrics);

        await Assert.ThrowsExactlyAsync<ArgumentOutOfRangeException>(() =>
            service.GetHomeViewAsync(Request with { CurrentRadiusMeters = 501 }));
        await Assert.ThrowsExactlyAsync<ArgumentOutOfRangeException>(() =>
            service.GetHomeViewAsync(Request with { HomeLatitude = 91 }));
    }

    private static BusStopDto Stop(
        string stopId,
        string name,
        double latitude,
        double longitude,
        params string[] lineIds) =>
        new(stopId, name, latitude, longitude, 0, lineIds);

    private static RouteDetailsDto Route(string routeId, params RouteVariantDto[] variants) =>
        new(routeId, routeId, variants);

    private static RouteVariantDto Variant(
        string routeId,
        string variantId,
        string destination,
        params RouteStopDto[] stops) =>
        new(routeId, variantId, variantId, destination, stops, []);

    private static RouteStopDto RouteStop(
        string stopId,
        string name,
        double latitude,
        double longitude,
        int sequence) =>
        new(stopId, name, sequence, latitude, longitude);

    private static LiveVehicleDto Vehicle(
        string routeId,
        string variantId,
        string vehicleId,
        double? latitude,
        double? longitude) =>
        new(
            vehicleId,
            routeId,
            variantId,
            "North Terminal",
            null,
            latitude,
            longitude,
            null,
            new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero),
            false,
            variantId);

    private sealed class StubStopCatalogClient(
        IReadOnlyDictionary<(double Latitude, double Longitude), IReadOnlyList<BusStopDto>> stops)
        : IStopCatalogClient
    {
        public Task<IReadOnlyList<BusStopDto>> SearchStopsAsync(
            double latitude,
            double longitude,
            int radiusMeters,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(
                stops.TryGetValue((latitude, longitude), out var result)
                    ? result
                    : []);
    }

    private sealed class StubRouteCatalogClient(
        IReadOnlyDictionary<string, RouteDetailsDto> routes) : IRouteCatalogClient
    {
        public Task<IReadOnlyList<RouteSearchResultDto>> SearchAsync(
            string query,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<RouteSearchResultDto>>([]);

        public Task<RouteDetailsDto?> GetRouteAsync(
            string routeId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(routes.TryGetValue(routeId, out var route) ? route : null);
    }

    private sealed class StubLiveVehicleService(
        Func<RouteDetailsDto, string, LiveVehicleFeedDto> feed) : ILiveVehicleService
    {
        public int CallCount { get; private set; }

        public Task<LiveVehicleFeedDto> GetVehiclesAsync(
            RouteDetailsDto route,
            string variantId,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            return Task.FromResult(feed(route, variantId));
        }

        public Task<LiveVehicleFeedDto> GetVehiclesForRouteAsync(
            RouteDetailsDto route,
            string selectedVariantId,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
