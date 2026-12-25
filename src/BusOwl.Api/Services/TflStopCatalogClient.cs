using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using BusOwl.Contracts;
using BusOwl.Domain;
using Microsoft.Extensions.Caching.Memory;

namespace BusOwl.Api.Services;

public sealed class TflStopCatalogClient(
    HttpClient httpClient,
    IMemoryCache memoryCache,
    BusOwlMetrics metrics) : IStopCatalogClient
{
    private static readonly TimeSpan StopSearchCacheDuration = TimeSpan.FromMinutes(5);

    public async Task<IReadOnlyList<BusStopDto>> SearchStopsAsync(
        double latitude,
        double longitude,
        int radiusMeters,
        CancellationToken cancellationToken = default)
    {
        if (!HomeAreaRules.IsValidCoordinate(latitude, longitude))
        {
            throw new ArgumentOutOfRangeException(nameof(latitude));
        }

        if (!HomeAreaRules.IsValidHomeRadius(radiusMeters))
        {
            throw new ArgumentOutOfRangeException(nameof(radiusMeters));
        }

        var cacheKey = string.Create(
            CultureInfo.InvariantCulture,
            $"tfl-stop-search:{latitude:F5}:{longitude:F5}:{radiusMeters}");
        if (memoryCache.TryGetValue(
                cacheKey,
                out IReadOnlyList<BusStopDto>? cached) &&
            cached is not null)
        {
            metrics.RecordTflCacheLookup(BusOwlMetrics.TflStopSearchOperation, cacheHit: true);
            return cached;
        }

        metrics.RecordTflCacheLookup(BusOwlMetrics.TflStopSearchOperation, cacheHit: false);
        var requestStartedAt = Stopwatch.GetTimestamp();
        try
        {
            var requestUri = string.Create(
                CultureInfo.InvariantCulture,
                $"StopPoint?lat={latitude:F6}&lon={longitude:F6}&radius={radiusMeters}&stopTypes=NaptanPublicBusCoachTram&modes=bus");
            using var response = await httpClient.GetAsync(
                requestUri,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            response.EnsureSuccessStatusCode();

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(
                stream,
                cancellationToken: cancellationToken);
            var stopPoints = GetRequiredArray(document.RootElement, "stopPoints");
            var stops = new Dictionary<string, BusStopDto>(StringComparer.OrdinalIgnoreCase);
            foreach (var stopPoint in stopPoints.EnumerateArray())
            {
                if (stopPoint.ValueKind != JsonValueKind.Object ||
                    !HasBusMode(stopPoint))
                {
                    continue;
                }

                var stopId = ReadString(stopPoint, "id") ?? ReadString(stopPoint, "naptanId");
                var name = ReadString(stopPoint, "commonName") ?? ReadString(stopPoint, "name");
                if (stopId is null ||
                    name is null ||
                    !TryReadCoordinate(stopPoint, "lat", -90, 90, out var stopLatitude) ||
                    !TryReadCoordinate(stopPoint, "lon", -180, 180, out var stopLongitude))
                {
                    continue;
                }

                var lineIds = ParseLineIds(stopPoint);
                if (lineIds.Length == 0)
                {
                    continue;
                }

                var distanceMeters = GeoDistance.Meters(
                    latitude,
                    longitude,
                    stopLatitude,
                    stopLongitude);
                if (!double.IsFinite(distanceMeters) || distanceMeters > radiusMeters)
                {
                    continue;
                }

                stops.TryAdd(
                    stopId,
                    new BusStopDto(
                        stopId,
                        name,
                        stopLatitude,
                        stopLongitude,
                        Math.Round(distanceMeters, 1),
                        lineIds));
            }

            var orderedStops = stops.Values
                .OrderBy(stop => stop.DistanceMeters)
                .ThenBy(stop => stop.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(stop => stop.StopId, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            memoryCache.Set(cacheKey, orderedStops, StopSearchCacheDuration);
            metrics.RecordTflRequest(
                BusOwlMetrics.TflStopSearchOperation,
                BusOwlMetrics.OutcomeSuccess,
                Stopwatch.GetElapsedTime(requestStartedAt));
            return orderedStops;
        }
        catch
        {
            metrics.RecordTflRequest(
                BusOwlMetrics.TflStopSearchOperation,
                BusOwlMetrics.OutcomeError,
                Stopwatch.GetElapsedTime(requestStartedAt));
            throw;
        }
    }

    private static bool HasBusMode(JsonElement stopPoint)
    {
        if (!stopPoint.TryGetProperty("modes", out var modes))
        {
            return true;
        }

        if (modes.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        return modes.EnumerateArray().Any(mode =>
            mode.ValueKind == JsonValueKind.String &&
            string.Equals(mode.GetString(), "bus", StringComparison.OrdinalIgnoreCase));
    }

    private static string[] ParseLineIds(JsonElement stopPoint)
    {
        if (!stopPoint.TryGetProperty("lines", out var lines) ||
            lines.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var lineIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.EnumerateArray())
        {
            if (line.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var lineId = ReadString(line, "id") ?? ReadString(line, "name");
            if (TflRouteCatalogClient.IsValidRouteId(lineId))
            {
                lineIds.Add(lineId!);
            }
        }

        return lineIds
            .OrderBy(lineId => lineId, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static JsonElement GetRequiredArray(JsonElement element, string propertyName)
    {
        if (element.TryGetProperty(propertyName, out var property) &&
            property.ValueKind == JsonValueKind.Array)
        {
            return property;
        }

        throw new InvalidDataException($"TfL stop response is missing array '{propertyName}'.");
    }

    private static string? ReadString(JsonElement element, string propertyName)
    {
        if (element.TryGetProperty(propertyName, out var property) &&
            property.ValueKind == JsonValueKind.String)
        {
            var value = property.GetString()?.Trim();
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }

        return null;
    }

    private static bool TryReadCoordinate(
        JsonElement element,
        string propertyName,
        double minimum,
        double maximum,
        out double coordinate)
    {
        coordinate = default;
        return element.TryGetProperty(propertyName, out var property) &&
            property.ValueKind == JsonValueKind.Number &&
            property.TryGetDouble(out coordinate) &&
            double.IsFinite(coordinate) &&
            coordinate >= minimum &&
            coordinate <= maximum;
    }
}
