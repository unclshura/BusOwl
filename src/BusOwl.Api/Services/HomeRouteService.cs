using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using BusOwl.Contracts;
using BusOwl.Domain;

namespace BusOwl.Api.Services;

public sealed record HomeViewRequest(
    double CurrentLatitude,
    double CurrentLongitude,
    int CurrentRadiusMeters,
    double HomeLatitude,
    double HomeLongitude,
    int HomeRadiusMeters);

public interface IHomeRouteService
{
    Task<HomeViewDto> GetHomeViewAsync(
        HomeViewRequest request,
        CancellationToken cancellationToken = default);
}

public sealed partial class HomeRouteService(
    IStopCatalogClient stopCatalog,
    IRouteCatalogClient routeCatalog,
    ILiveVehicleService liveVehicleService,
    ILogger<HomeRouteService> logger,
    BusOwlMetrics metrics) : IHomeRouteService
{
    private const int RouteFetchConcurrency = 4;

    public async Task<HomeViewDto> GetHomeViewAsync(
        HomeViewRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!HomeAreaRules.IsValidCoordinate(request.CurrentLatitude, request.CurrentLongitude))
        {
            throw new ArgumentOutOfRangeException(nameof(request));
        }

        if (!HomeAreaRules.IsValidCoordinate(request.HomeLatitude, request.HomeLongitude))
        {
            throw new ArgumentOutOfRangeException(nameof(request));
        }

        if (!HomeAreaRules.IsValidCurrentRadius(request.CurrentRadiusMeters) ||
            !HomeAreaRules.IsValidHomeRadius(request.HomeRadiusMeters))
        {
            throw new ArgumentOutOfRangeException(nameof(request));
        }

        var requestStartedAt = Stopwatch.GetTimestamp();
        var currentStopsTask = stopCatalog.SearchStopsAsync(
            request.CurrentLatitude,
            request.CurrentLongitude,
            request.CurrentRadiusMeters,
            cancellationToken);
        var homeStopsTask = stopCatalog.SearchStopsAsync(
            request.HomeLatitude,
            request.HomeLongitude,
            request.HomeRadiusMeters,
            cancellationToken);
        await Task.WhenAll(currentStopsTask, homeStopsTask);

        var currentStops = await currentStopsTask;
        var homeStops = await homeStopsTask;
        if (currentStops.Count == 0 || homeStops.Count == 0)
        {
            metrics.RecordHomeRequest(
                BusOwlMetrics.HomeOutcomeNoStops,
                Stopwatch.GetElapsedTime(requestStartedAt),
                matchedRoutes: 0);
            return CreateEmptyView(
                request,
                currentStops,
                homeStops,
                [],
                [],
                true,
                currentStops.Count == 0
                    ? $"No bus stops were found within {request.CurrentRadiusMeters} m of your current location."
                    : "No bus stops were found within the home radius.");
        }

        var matchedRouteIds = currentStops
            .SelectMany(stop => stop.LineIds)
            .Intersect(
                homeStops.SelectMany(stop => stop.LineIds),
                StringComparer.OrdinalIgnoreCase)
            .OrderBy(RouteSortKey)
            .ThenBy(routeId => routeId, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (matchedRouteIds.Length == 0)
        {
            metrics.RecordHomeRequest(
                BusOwlMetrics.HomeOutcomeNoMatchedRoutes,
                Stopwatch.GetElapsedTime(requestStartedAt),
                matchedRoutes: 0);
            return CreateEmptyView(
                request,
                currentStops,
                homeStops,
                [],
                [],
                true,
                "No bus routes connect your current area with your home stops.");
        }

        var homeStopIds = homeStops
            .Select(stop => stop.StopId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var failedRouteIds = new ConcurrentBag<string>();
        using var concurrency = new SemaphoreSlim(RouteFetchConcurrency, RouteFetchConcurrency);
        var routeTasks = matchedRouteIds
            .Select(async routeId =>
            {
                await concurrency.WaitAsync(cancellationToken);
                try
                {
                    var route = await routeCatalog.GetRouteAsync(routeId, cancellationToken);
                    if (route is null)
                    {
                        failedRouteIds.Add(routeId);
                        metrics.RecordHomeRouteFetchFailure();
                        return null;
                    }

                    var homeServingVariants = route.Variants
                        .Where(variant => variant.Stops.Any(stop =>
                            homeStopIds.Contains(stop.StopId)))
                        .ToArray();
                    return homeServingVariants.Length == 0
                        ? null
                        : route with { Variants = homeServingVariants };
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    failedRouteIds.Add(routeId);
                    metrics.RecordHomeRouteFetchFailure();
                    LogRouteFetchFailed(logger, routeId, nameof(TimeoutException));
                    return null;
                }
                catch (Exception exception) when (
                    exception is HttpRequestException or
                        InvalidDataException or
                        JsonException or
                        InvalidOperationException)
                {
                    failedRouteIds.Add(routeId);
                    metrics.RecordHomeRouteFetchFailure();
                    LogRouteFetchFailed(logger, routeId, exception.GetType().Name);
                    return null;
                }
                finally
                {
                    concurrency.Release();
                }
            })
            .ToArray();
        var routes = (await Task.WhenAll(routeTasks))
            .OfType<RouteDetailsDto>()
            .ToArray();
        if (routes.Length == 0)
        {
            metrics.RecordHomeRequest(
                BusOwlMetrics.HomeOutcomeRoutesUnavailable,
                Stopwatch.GetElapsedTime(requestStartedAt),
                matchedRouteIds.Length);
            return CreateEmptyView(
                request,
                currentStops,
                homeStops,
                matchedRouteIds,
                [],
                true,
                "Matched routes could not be loaded from TfL.");
        }

        var vehicles = new List<LiveVehicleDto>();
        var vehicleFeedAvailable = true;
        DateTimeOffset? fetchedAtUtc = null;
        foreach (var route in routes)
        {
            foreach (var variant in route.Variants)
            {
                var homeSequences = variant.Stops
                    .Where(stop => homeStopIds.Contains(stop.StopId))
                    .Select(stop => stop.Sequence)
                    .ToArray();
                if (homeSequences.Length == 0)
                {
                    continue;
                }

                var lastHomeSequence = homeSequences.Max();
                var feed = await liveVehicleService.GetVehiclesAsync(
                    route,
                    variant.VariantId,
                    cancellationToken);
                vehicleFeedAvailable &= feed.IsAvailable;
                if (feed.FetchedAtUtc is { } feedFetchedAt &&
                    (fetchedAtUtc is null || feedFetchedAt > fetchedAtUtc))
                {
                    fetchedAtUtc = feedFetchedAt;
                }

                foreach (var vehicle in feed.Vehicles)
                {
                    if (vehicle.Latitude is not { } latitude ||
                        vehicle.Longitude is not { } longitude ||
                        !double.IsFinite(latitude) ||
                        !double.IsFinite(longitude) ||
                        !IsTowardsHome(latitude, longitude, variant.Stops, lastHomeSequence))
                    {
                        continue;
                    }

                    vehicles.Add(vehicle);
                }
            }
        }

        var orderedVehicles = vehicles
            .DistinctBy(
                vehicle => string.Join('\0', vehicle.RouteId, vehicle.VehicleId),
                StringComparer.OrdinalIgnoreCase)
            .OrderBy(vehicle => RouteSortKey(vehicle.RouteId))
            .ThenBy(vehicle => vehicle.RouteId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(vehicle => vehicle.VehicleId, StringComparer.Ordinal)
            .ToArray();
        string? message = null;
        if (!vehicleFeedAvailable)
        {
            message = "The live vehicle feed is temporarily unavailable; matched routes are shown without live buses.";
        }
        else if (orderedVehicles.Length == 0)
        {
            message = "No buses are currently heading towards home on the matched routes.";
        }

        metrics.RecordHomeRequest(
            BusOwlMetrics.HomeOutcomeOk,
            Stopwatch.GetElapsedTime(requestStartedAt),
            matchedRouteIds.Length);
        return new HomeViewDto(
            request.CurrentLatitude,
            request.CurrentLongitude,
            request.CurrentRadiusMeters,
            request.HomeLatitude,
            request.HomeLongitude,
            request.HomeRadiusMeters,
            currentStops,
            homeStops,
            matchedRouteIds,
            routes,
            orderedVehicles,
            fetchedAtUtc,
            vehicleFeedAvailable,
            message);
    }

    private static HomeViewDto CreateEmptyView(
        HomeViewRequest request,
        IReadOnlyList<BusStopDto> currentStops,
        IReadOnlyList<BusStopDto> homeStops,
        IReadOnlyList<string> matchedRouteIds,
        IReadOnlyList<RouteDetailsDto> routes,
        bool vehicleFeedAvailable,
        string? message) =>
        new(
            request.CurrentLatitude,
            request.CurrentLongitude,
            request.CurrentRadiusMeters,
            request.HomeLatitude,
            request.HomeLongitude,
            request.HomeRadiusMeters,
            currentStops,
            homeStops,
            matchedRouteIds,
            routes,
            [],
            null,
            vehicleFeedAvailable,
            message);

    private static bool IsTowardsHome(
        double latitude,
        double longitude,
        IReadOnlyList<RouteStopDto> stops,
        int lastHomeSequence)
    {
        RouteStopDto? nearestStop = null;
        var nearestDistance = double.PositiveInfinity;
        foreach (var stop in stops)
        {
            var distance = GeoDistance.Meters(
                latitude,
                longitude,
                stop.Latitude,
                stop.Longitude);
            if (!double.IsFinite(distance))
            {
                continue;
            }

            if (distance < nearestDistance ||
                (distance == nearestDistance &&
                 nearestStop is not null &&
                 stop.Sequence < nearestStop.Sequence))
            {
                nearestStop = stop;
                nearestDistance = distance;
            }
        }

        return nearestStop is not null && nearestStop.Sequence <= lastHomeSequence;
    }

    private static int RouteSortKey(string routeId) =>
        int.TryParse(routeId, out var numericRouteId) ? numericRouteId : int.MaxValue;

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "TfL route details for route {RouteId} could not be loaded ({ExceptionType}).")]
    private static partial void LogRouteFetchFailed(
        ILogger logger,
        string routeId,
        string exceptionType);
}
