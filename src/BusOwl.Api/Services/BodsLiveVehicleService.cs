using System.Diagnostics;
using System.Net.Http;
using System.Xml;
using BusOwl.Contracts;
using BusOwl.Domain;

namespace BusOwl.Api.Services;

public sealed partial class BodsLiveVehicleService(
    IBodsVehicleFeedClient feedClient,
    TimeProvider timeProvider,
    ILogger<BodsLiveVehicleService> logger,
    BusOwlMetrics metrics) : ILiveVehicleService, IDisposable
{
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan MaximumDisplayAge = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan MaximumFutureSkew = TimeSpan.FromSeconds(30);

    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private CachedFeed _cachedFeed = CachedFeed.Empty;

    public Task<LiveVehicleFeedDto> GetVehiclesAsync(
        RouteDetailsDto route,
        string variantId,
        CancellationToken cancellationToken = default) =>
        GetVehiclesCoreAsync(route, variantId, includeOppositeDirection: false, cancellationToken);

    public Task<LiveVehicleFeedDto> GetVehiclesForRouteAsync(
        RouteDetailsDto route,
        string selectedVariantId,
        CancellationToken cancellationToken = default) =>
        GetVehiclesCoreAsync(route, selectedVariantId, includeOppositeDirection: true, cancellationToken);

    private async Task<LiveVehicleFeedDto> GetVehiclesCoreAsync(
        RouteDetailsDto route,
        string variantId,
        bool includeOppositeDirection,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(route);
        if (!route.Variants.Any(variant =>
                string.Equals(variant.VariantId, variantId, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ArgumentException(
                $"Route '{route.RouteId}' does not contain direction '{variantId}'.",
                nameof(variantId));
        }

        var cachedFeed = Volatile.Read(ref _cachedFeed);
        if (timeProvider.GetUtcNow() >= cachedFeed.RefreshAfterUtc)
        {
            cachedFeed = await RefreshAsync(cachedFeed, cancellationToken);
        }

        var now = timeProvider.GetUtcNow();
        var vehicles = cachedFeed.Positions
            .Where(position => IsForRequestedRoute(position, route.RouteId))
            .OrderByDescending(position => position.RecordedAtUtc)
            .DistinctBy(position => position.VehicleId, StringComparer.OrdinalIgnoreCase)
            .Select(position =>
            {
                var resolvedVariantId = ResolveVariant(position, route);
                if (resolvedVariantId is null)
                {
                    metrics.RecordBodsVariantUnresolved();
                }

                return (Position: position, VariantId: resolvedVariantId);
            })
            .Where(item => item.VariantId is not null &&
                (includeOppositeDirection ||
                    string.Equals(item.VariantId, variantId, StringComparison.OrdinalIgnoreCase)))
            .Select(item => ToDto(item.Position, route.RouteId, item.VariantId!, now, GetVariantDirection(route, item.VariantId!)))
            .OfType<LiveVehicleDto>()
            .OrderBy(vehicle => vehicle.VehicleId, StringComparer.Ordinal)
            .ToArray();

        return new LiveVehicleFeedDto(
            cachedFeed.FetchedAtUtc,
            cachedFeed.IsAvailable,
            cachedFeed.IsAvailable ? null : "The live vehicle feed is temporarily unavailable.",
            vehicles);
    }

    private async Task<CachedFeed> RefreshAsync(
        CachedFeed cachedFeed,
        CancellationToken cancellationToken)
    {
        await _refreshLock.WaitAsync(cancellationToken);
        try
        {
            cachedFeed = Volatile.Read(ref _cachedFeed);
            var now = timeProvider.GetUtcNow();
            if (now < cachedFeed.RefreshAfterUtc)
            {
                return cachedFeed;
            }

            var refreshStartedAt = Stopwatch.GetTimestamp();
            try
            {
                var positions = await feedClient.GetPositionsAsync(cancellationToken);
                var fetchedAtUtc = timeProvider.GetUtcNow();
                var mergedPositions = MergePositions(cachedFeed.Positions, positions, fetchedAtUtc);
                cachedFeed = new CachedFeed(
                    mergedPositions,
                    fetchedAtUtc,
                    fetchedAtUtc + RefreshInterval,
                    true);
                metrics.RecordBodsFeedRefreshSuccess(
                    fetchedAtUtc,
                    positions.Count,
                    mergedPositions.Length);
                metrics.RecordBodsFeedRefresh(
                    BusOwlMetrics.OutcomeSuccess,
                    Stopwatch.GetElapsedTime(refreshStartedAt));
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                cachedFeed = cachedFeed with
                {
                    RefreshAfterUtc = timeProvider.GetUtcNow() + RefreshInterval,
                    IsAvailable = false
                };
                metrics.RecordBodsFeedRefresh(
                    BusOwlMetrics.OutcomeTimeout,
                    Stopwatch.GetElapsedTime(refreshStartedAt));
                LogRefreshTimedOut(logger);
            }
            catch (Exception exception) when (
                exception is HttpRequestException or
                    InvalidDataException or
                    InvalidOperationException or
                    XmlException)
            {
                cachedFeed = cachedFeed with
                {
                    RefreshAfterUtc = timeProvider.GetUtcNow() + RefreshInterval,
                    IsAvailable = false
                };
                metrics.RecordBodsFeedRefresh(
                    BusOwlMetrics.OutcomeFailure,
                    Stopwatch.GetElapsedTime(refreshStartedAt));
                LogRefreshFailed(logger, exception.GetType().Name);
            }

            Volatile.Write(ref _cachedFeed, cachedFeed);
            return cachedFeed;
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    private static BodsVehiclePosition[] MergePositions(
        IReadOnlyList<BodsVehiclePosition> previousPositions,
        IReadOnlyList<BodsVehiclePosition> currentPositions,
        DateTimeOffset now)
    {
        var mergedPositions = new Dictionary<string, BodsVehiclePosition>(
            StringComparer.OrdinalIgnoreCase);
        foreach (var position in previousPositions
                     .Concat(currentPositions)
                     .OrderByDescending(position => position.RecordedAtUtc))
        {
            var age = now - position.RecordedAtUtc;
            if (age > MaximumDisplayAge || age < -MaximumFutureSkew)
            {
                continue;
            }

            var key = string.Join(
                '\0',
                position.OperatorRef,
                position.PublishedLineName,
                position.VehicleId);
            mergedPositions.TryAdd(key, position);
        }

        return mergedPositions.Values.ToArray();
    }

    private static LiveVehicleDto? ToDto(
        BodsVehiclePosition position,
        string routeId,
        string variantId,
        DateTimeOffset now,
        string? direction)
    {
        var age = now - position.RecordedAtUtc;
        if (age > MaximumDisplayAge || age < -MaximumFutureSkew)
        {
            return null;
        }

        return new LiveVehicleDto(
            position.VehicleId,
            routeId,
            variantId,
            position.Destination,
            position.TripId,
            position.Latitude,
            position.Longitude,
            position.BearingDegrees,
            position.RecordedAtUtc,
            age > StaleAfter,
            direction);
    }

    private static string? GetVariantDirection(RouteDetailsDto route, string variantId) =>
        route.Variants
            .FirstOrDefault(variant =>
                string.Equals(variant.VariantId, variantId, StringComparison.OrdinalIgnoreCase))
            ?.Direction;

    private static bool IsForRequestedRoute(BodsVehiclePosition position, string routeId) =>
        string.Equals(position.OperatorRef, "TFLO", StringComparison.OrdinalIgnoreCase) &&
        string.Equals(position.PublishedLineName, routeId, StringComparison.OrdinalIgnoreCase);

    private static string? ResolveVariant(BodsVehiclePosition position, RouteDetailsDto route)
    {
        var variantFromReference = GetUniqueVariantMatch(
            route.Variants
                .Where(variant =>
                    variant.Stops.Count > 0 &&
                    string.Equals(
                        position.DestinationRef,
                        variant.Stops[^1].StopId,
                        StringComparison.OrdinalIgnoreCase))
                .Select(variant => variant.VariantId));
        var variantFromName = GetUniqueVariantMatch(
            route.Variants
                .Where(variant => DestinationsMatch(position.Destination, variant.Destination))
                .Select(variant => variant.VariantId));

        if (variantFromReference is not null &&
            variantFromName is not null &&
            !string.Equals(variantFromReference, variantFromName, StringComparison.Ordinal))
        {
            return null;
        }

        return variantFromReference ?? variantFromName;
    }

    private static string? GetUniqueVariantMatch(IEnumerable<string> matches)
    {
        using var enumerator = matches.Distinct(StringComparer.OrdinalIgnoreCase).GetEnumerator();
        if (!enumerator.MoveNext())
        {
            return null;
        }

        var match = enumerator.Current;
        return enumerator.MoveNext() ? null : match;
    }

    private static bool DestinationsMatch(string? first, string? second)
    {
        var normalizedFirst = NormalizeDestination(first);
        var normalizedSecond = NormalizeDestination(second);
        return normalizedFirst.Length > 0 &&
            normalizedSecond.Length > 0 &&
            (string.Equals(normalizedFirst, normalizedSecond, StringComparison.Ordinal) ||
             normalizedFirst.EndsWith(normalizedSecond, StringComparison.Ordinal) ||
             normalizedSecond.EndsWith(normalizedFirst, StringComparison.Ordinal));
    }

    private static string NormalizeDestination(string? destination) =>
        string.Concat((destination ?? string.Empty)
            .Where(char.IsLetterOrDigit)
            .Select(char.ToLowerInvariant));

    public void Dispose() => _refreshLock.Dispose();

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "BODS vehicle feed refresh timed out.")]
    private static partial void LogRefreshTimedOut(ILogger logger);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "BODS vehicle feed refresh failed ({ExceptionType}).")]
    private static partial void LogRefreshFailed(ILogger logger, string exceptionType);

    private sealed record CachedFeed(
        IReadOnlyList<BodsVehiclePosition> Positions,
        DateTimeOffset? FetchedAtUtc,
        DateTimeOffset RefreshAfterUtc,
        bool IsAvailable)
    {
        public static CachedFeed Empty { get; } =
            new([], null, DateTimeOffset.MinValue, false);
    }
}
