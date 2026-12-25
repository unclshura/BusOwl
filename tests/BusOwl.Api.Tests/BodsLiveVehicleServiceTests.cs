using BusOwl.Api.Services;
using BusOwl.Contracts;
using Microsoft.Extensions.Logging.Abstractions;

namespace BusOwl.Api.Tests;

[TestClass]
public sealed class BodsLiveVehicleServiceTests
{
    [TestMethod]
    public async Task GetVehiclesAsyncThrottlesRetriesWhenTheFeedIsUnavailable()
    {
        var feedClient = new FailingBodsVehicleFeedClient();
        using var metrics = new BusOwlMetrics();
        var service = new BodsLiveVehicleService(
            feedClient,
            new FixedTimeProvider(new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero)),
            NullLogger<BodsLiveVehicleService>.Instance,
            metrics);

        var route = CreateRoute(
            "42",
            ("inbound", "North Terminal", "STOP-B"),
            ("outbound", "South Terminal", "STOP-A"));
        var first = await service.GetVehiclesAsync(route, "inbound");
        var second = await service.GetVehiclesAsync(route, "inbound");

        Assert.IsFalse(first.IsAvailable);
        Assert.IsFalse(second.IsAvailable);
        Assert.AreEqual(1, feedClient.CallCount);
    }

    [TestMethod]
    public async Task GetVehiclesAsyncResolvesByDestinationAndHidesAmbiguousOrOldPositions()
    {
        var now = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
        var feedClient = new StubBodsVehicleFeedClient(
        [
            Position("IN-LIVE", "STOP-B", "North Terminal", "1", now.AddSeconds(-10)),
            Position("IN-LIVE", "STOP-B", "North Terminal", "1", now.AddSeconds(-20)),
            Position("IN-STALE", "STOP-B", "North Terminal", "1", now.AddSeconds(-70)),
            Position("OUT-LIVE", "STOP-A", "South Terminal", "2", now.AddSeconds(-12)),
            Position("AMBIGUOUS", null, "Central", "2", now.AddSeconds(-10)),
            Position("CONFLICT", "STOP-B", "South Terminal", "2", now.AddSeconds(-10)),
            Position("TOO-OLD", "STOP-B", "North Terminal", "1", now.AddMinutes(-3).AddSeconds(-1)),
            Position("FUTURE", "STOP-B", "North Terminal", "1", now.AddSeconds(31))
        ]);
        using var metrics = new BusOwlMetrics();
        var service = new BodsLiveVehicleService(
            feedClient,
            new FixedTimeProvider(now),
            NullLogger<BodsLiveVehicleService>.Instance,
            metrics);
        var route = CreateRoute(
            "42",
            ("inbound", "North Terminal", "STOP-B"),
            ("outbound", "South Terminal", "STOP-A"));

        var inbound = await service.GetVehiclesAsync(route, "inbound");
        var outbound = await service.GetVehiclesAsync(route, "outbound");

        Assert.IsTrue(inbound.IsAvailable);
        Assert.AreEqual(2, inbound.Vehicles.Count);
        Assert.IsFalse(inbound.Vehicles.Single(vehicle => vehicle.VehicleId == "IN-LIVE").IsStale);
        Assert.AreEqual(
            now.AddSeconds(-10),
            inbound.Vehicles.Single(vehicle => vehicle.VehicleId == "IN-LIVE").RecordedAtUtc);
        Assert.IsTrue(inbound.Vehicles.Single(vehicle => vehicle.VehicleId == "IN-STALE").IsStale);
        Assert.AreEqual("inbound", inbound.Vehicles[0].VariantId);
        Assert.AreEqual(1, outbound.Vehicles.Count);
        Assert.AreEqual("OUT-LIVE", outbound.Vehicles[0].VehicleId);
        Assert.AreEqual(1, feedClient.CallCount);
    }

    [TestMethod]
    public async Task GetVehiclesForRouteAsyncReturnsBothDirectionsWithResolvedVariantIds()
    {
        var now = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
        var feedClient = new StubBodsVehicleFeedClient(
        [
            Position("IN-LIVE", "STOP-B", "North Terminal", "1", now.AddSeconds(-10)),
            Position("OUT-LIVE", "STOP-A", "South Terminal", "2", now.AddSeconds(-12)),
            Position("AMBIGUOUS", null, "Central", "2", now.AddSeconds(-10)),
            Position("CONFLICT", "STOP-B", "South Terminal", "2", now.AddSeconds(-10))
        ]);
        using var metrics = new BusOwlMetrics();
        var service = new BodsLiveVehicleService(
            feedClient,
            new FixedTimeProvider(now),
            NullLogger<BodsLiveVehicleService>.Instance,
            metrics);
        var route = CreateRoute(
            "42",
            ("inbound", "North Terminal", "STOP-B"),
            ("outbound", "South Terminal", "STOP-A"));

        var feed = await service.GetVehiclesForRouteAsync(route, "inbound");

        Assert.AreEqual(2, feed.Vehicles.Count);
        Assert.AreEqual(
            "inbound",
            feed.Vehicles.Single(vehicle => vehicle.VehicleId == "IN-LIVE").VariantId);
        Assert.AreEqual(
            "outbound",
            feed.Vehicles.Single(vehicle => vehicle.VehicleId == "OUT-LIVE").VariantId);
        await Assert.ThrowsExactlyAsync<ArgumentException>(
            () => service.GetVehiclesForRouteAsync(route, "sideways"));
    }

    [TestMethod]
    public async Task GetVehiclesAsyncKeepsMissingBusesStaleUntilThreeMinutesAfterTheirLastPosition()
    {
        var now = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
        var timeProvider = new MutableTimeProvider(now);
        var feedClient = new SequencedBodsVehicleFeedClient(
        [
            [
                Position("MISSING", "STOP-B", "North Terminal", "1", now),
                Position("ACTIVE", "STOP-B", "North Terminal", "1", now)
            ],
            [
                Position(
                    "ACTIVE",
                    "STOP-B",
                    "North Terminal",
                    "1",
                    now.AddSeconds(75))
            ],
            []
        ]);
        using var metrics = new BusOwlMetrics();
        var service = new BodsLiveVehicleService(
            feedClient,
            timeProvider,
            NullLogger<BodsLiveVehicleService>.Instance,
            metrics);
        var route = CreateRoute(
            "42",
            ("inbound", "North Terminal", "STOP-B"),
            ("outbound", "South Terminal", "STOP-A"));

        var initial = await service.GetVehiclesAsync(route, "inbound");
        timeProvider.Advance(TimeSpan.FromSeconds(75));
        var afterMissingSnapshot = await service.GetVehiclesAsync(route, "inbound");

        Assert.AreEqual(2, initial.Vehicles.Count);
        var missingVehicle = afterMissingSnapshot.Vehicles.Single(vehicle =>
            vehicle.VehicleId == "MISSING");
        Assert.IsTrue(missingVehicle.IsStale);
        Assert.IsFalse(afterMissingSnapshot.Vehicles.Single(vehicle =>
            vehicle.VehicleId == "ACTIVE").IsStale);

        timeProvider.Advance(TimeSpan.FromMinutes(2));
        var afterThreeMinutes = await service.GetVehiclesAsync(route, "inbound");

        Assert.IsFalse(afterThreeMinutes.Vehicles.Any(vehicle => vehicle.VehicleId == "MISSING"));
        Assert.IsTrue(afterThreeMinutes.Vehicles.Single(vehicle =>
            vehicle.VehicleId == "ACTIVE").IsStale);
    }

    [TestMethod]
    public async Task GetVehiclesAsyncMatchesSelectedRouteAgainstTfLTerminalStopsAndNames()
    {
        var now = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
        var feedClient = new StubBodsVehicleFeedClient(
        [
            Position("OTHER-IN", "17-IN-STOP", "East Terminal", "91", now, "17"),
            Position("OTHER-OUT", null, "West Terminal", "7", now, "17"),
            Position("OTHER-CONFLICT", "17-IN-STOP", "West Terminal", "7", now, "17"),
            Position("UNRELATED", "OTHER-STOP", "North Terminal", "1", now, "42")
        ]);
        using var metrics = new BusOwlMetrics();
        var service = new BodsLiveVehicleService(
            feedClient,
            new FixedTimeProvider(now),
            NullLogger<BodsLiveVehicleService>.Instance,
            metrics);
        var route = CreateRoute(
            "17",
            ("inbound", "East Terminal", "17-IN-STOP"),
            ("outbound", "West Terminal", "17-OUT-STOP"));

        var inbound = await service.GetVehiclesAsync(route, "inbound");
        var outbound = await service.GetVehiclesAsync(route, "outbound");

        Assert.AreEqual("OTHER-IN", inbound.Vehicles.Single().VehicleId);
        Assert.AreEqual("17", inbound.Vehicles.Single().RouteId);
        Assert.AreEqual("OTHER-OUT", outbound.Vehicles.Single().VehicleId);
        Assert.AreEqual("outbound", outbound.Vehicles.Single().VariantId);
        Assert.AreEqual(1, feedClient.CallCount);
    }

    private static BodsVehiclePosition Position(
        string vehicleId,
        string? destinationRef,
        string? destination,
        string? directionRef,
        DateTimeOffset recordedAtUtc,
        string routeId = "42") =>
        new(
            "TFLO",
            routeId,
            vehicleId,
            destinationRef,
            destination,
            directionRef,
            null,
            51.4,
            0.02,
            null,
            recordedAtUtc);

    private static RouteDetailsDto CreateRoute(
        string routeId,
        params (string VariantId, string Destination, string TerminalStopId)[] variants) =>
        new(
            routeId,
            routeId,
            variants.Select(variant =>
                new RouteVariantDto(
                    routeId,
                    variant.VariantId,
                    variant.VariantId,
                    variant.Destination,
                    [
                        new RouteStopDto("origin", "Origin", 1, 51.4, 0.02),
                        new RouteStopDto(
                            variant.TerminalStopId,
                            variant.Destination,
                            2,
                            51.41,
                            0.03)
                    ],
                    [])).ToArray());

    private sealed class StubBodsVehicleFeedClient(
        IReadOnlyList<BodsVehiclePosition> positions) : IBodsVehicleFeedClient
    {
        public int CallCount { get; private set; }

        public Task<IReadOnlyList<BodsVehiclePosition>> GetPositionsAsync(
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            return Task.FromResult(positions);
        }
    }

    private sealed class FailingBodsVehicleFeedClient : IBodsVehicleFeedClient
    {
        public int CallCount { get; private set; }

        public Task<IReadOnlyList<BodsVehiclePosition>> GetPositionsAsync(
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            return Task.FromException<IReadOnlyList<BodsVehiclePosition>>(
                new InvalidOperationException("Fixture failure."));
        }
    }

    private sealed class SequencedBodsVehicleFeedClient(
        IReadOnlyList<BodsVehiclePosition>[] snapshots) : IBodsVehicleFeedClient
    {
        private int _callCount;

        public Task<IReadOnlyList<BodsVehiclePosition>> GetPositionsAsync(
            CancellationToken cancellationToken = default)
        {
            var snapshot = snapshots[Math.Min(_callCount, snapshots.Length - 1)];
            _callCount++;
            return Task.FromResult(snapshot);
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class MutableTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = utcNow;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan duration) => _utcNow += duration;
    }
}
