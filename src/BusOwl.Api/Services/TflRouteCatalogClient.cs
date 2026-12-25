using System.Diagnostics;
using System.Net;
using System.Text.Json;
using BusOwl.Contracts;
using Microsoft.Extensions.Caching.Memory;

namespace BusOwl.Api.Services;

public sealed class TflRouteCatalogClient(
    HttpClient httpClient,
    IMemoryCache memoryCache,
    BusOwlMetrics metrics) : IRouteCatalogClient
{
    private static readonly TimeSpan SearchCacheDuration = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan RouteCacheDuration = TimeSpan.FromHours(1);
    private static readonly string[] RouteDirections = ["inbound", "outbound"];

    public async Task<IReadOnlyList<RouteSearchResultDto>> SearchAsync(
        string query,
        CancellationToken cancellationToken = default)
    {
        var normalizedQuery = query.Trim();
        if (normalizedQuery.Length is 0 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(query));
        }

        var cacheKey = $"tfl-route-search:{normalizedQuery.ToUpperInvariant()}";
        if (memoryCache.TryGetValue(
                cacheKey,
                out IReadOnlyList<RouteSearchResultDto>? cached) &&
            cached is not null)
        {
            metrics.RecordTflCacheLookup(BusOwlMetrics.TflRouteSearchOperation, cacheHit: true);
            return cached;
        }

        metrics.RecordTflCacheLookup(BusOwlMetrics.TflRouteSearchOperation, cacheHit: false);
        var requestStartedAt = Stopwatch.GetTimestamp();
        try
        {
            using var response = await httpClient.GetAsync(
                $"Line/Search/{Uri.EscapeDataString(normalizedQuery)}?modes=bus",
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            response.EnsureSuccessStatusCode();

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(
                stream,
                cancellationToken: cancellationToken);
            var matches = GetRequiredArray(document.RootElement, "searchMatches");
            var results = new Dictionary<string, RouteSearchResultDto>(StringComparer.OrdinalIgnoreCase);
            foreach (var match in matches.EnumerateArray())
            {
                if (!string.Equals(ReadString(match, "mode"), "bus", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var routeId = ReadString(match, "lineId");
                var name = ReadString(match, "lineName");
                if (string.IsNullOrWhiteSpace(routeId) || string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                results.TryAdd(routeId, new RouteSearchResultDto(routeId, name));
            }

            var orderedResults = results.Values
                .OrderBy(
                    result => string.Equals(result.RouteId, normalizedQuery, StringComparison.OrdinalIgnoreCase)
                        ? 0
                        : 1)
                .ThenBy(result => result.Name, StringComparer.OrdinalIgnoreCase)
                .Take(50)
                .ToArray();
            memoryCache.Set(cacheKey, orderedResults, SearchCacheDuration);
            metrics.RecordTflRequest(
                BusOwlMetrics.TflRouteSearchOperation,
                BusOwlMetrics.OutcomeSuccess,
                Stopwatch.GetElapsedTime(requestStartedAt));
            return orderedResults;
        }
        catch
        {
            metrics.RecordTflRequest(
                BusOwlMetrics.TflRouteSearchOperation,
                BusOwlMetrics.OutcomeError,
                Stopwatch.GetElapsedTime(requestStartedAt));
            throw;
        }
    }

    public async Task<RouteDetailsDto?> GetRouteAsync(
        string routeId,
        CancellationToken cancellationToken = default)
    {
        var normalizedRouteId = routeId.Trim();
        if (!IsValidRouteId(normalizedRouteId))
        {
            return null;
        }

        var cacheKey = $"tfl-route-details:{normalizedRouteId.ToUpperInvariant()}";
        if (memoryCache.TryGetValue(cacheKey, out RouteDetailsDto? cached))
        {
            metrics.RecordTflCacheLookup(BusOwlMetrics.TflRouteDetailsOperation, cacheHit: true);
            return cached;
        }

        metrics.RecordTflCacheLookup(BusOwlMetrics.TflRouteDetailsOperation, cacheHit: false);
        var requestStartedAt = Stopwatch.GetTimestamp();
        try
        {
            var variants = await Task.WhenAll(
                RouteDirections.Select(direction =>
                    GetVariantAsync(normalizedRouteId, direction, cancellationToken)));
            var availableVariants = variants.OfType<RouteVariantDto>().ToArray();
            if (availableVariants.Length == 0)
            {
                metrics.RecordTflRequest(
                    BusOwlMetrics.TflRouteDetailsOperation,
                    BusOwlMetrics.OutcomeNotFound,
                    Stopwatch.GetElapsedTime(requestStartedAt));
                return null;
            }

            var details = new RouteDetailsDto(
                normalizedRouteId,
                normalizedRouteId.ToUpperInvariant(),
                availableVariants);
            memoryCache.Set(cacheKey, details, RouteCacheDuration);
            metrics.RecordTflRequest(
                BusOwlMetrics.TflRouteDetailsOperation,
                BusOwlMetrics.OutcomeSuccess,
                Stopwatch.GetElapsedTime(requestStartedAt));
            return details;
        }
        catch
        {
            metrics.RecordTflRequest(
                BusOwlMetrics.TflRouteDetailsOperation,
                BusOwlMetrics.OutcomeError,
                Stopwatch.GetElapsedTime(requestStartedAt));
            throw;
        }
    }

    public static bool IsValidRouteId(string? routeId) =>
        !string.IsNullOrWhiteSpace(routeId) &&
        routeId.Length <= 12 &&
        routeId.All(char.IsLetterOrDigit);

    private async Task<RouteVariantDto?> GetVariantAsync(
        string routeId,
        string direction,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync(
            $"Line/{Uri.EscapeDataString(routeId)}/Route/Sequence/{direction}",
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(
            stream,
            cancellationToken: cancellationToken);
        var root = document.RootElement;
        var lineName = ReadString(root, "lineName") ?? routeId;
        var stopSequences = GetRequiredArray(root, "stopPointSequences");
        if (stopSequences.GetArrayLength() == 0)
        {
            return null;
        }

        var firstSequence = stopSequences[0];
        var stopPoints = GetRequiredArray(firstSequence, "stopPoint");
        var stops = new List<RouteStopDto>(stopPoints.GetArrayLength());
        var index = 0;
        foreach (var stopPoint in stopPoints.EnumerateArray())
        {
            var stopId = ReadString(stopPoint, "id");
            var name = ReadString(stopPoint, "name");
            if (stopId is not null &&
                name is not null &&
                TryReadCoordinate(stopPoint, "lat", -90, 90, out var latitude) &&
                TryReadCoordinate(stopPoint, "lon", -180, 180, out var longitude))
            {
                stops.Add(new RouteStopDto(
                    stopId,
                    name,
                    index + 1,
                    latitude,
                    longitude));
            }

            index++;
        }

        var geometry = ParseGeometry(GetRequiredArray(root, "lineStrings"));
        if (stops.Count < 2 || geometry.Count == 0)
        {
            throw new InvalidDataException(
                $"TfL returned incomplete route data for route '{routeId}' ({direction}).");
        }

        return new RouteVariantDto(
            routeId,
            direction,
            direction,
            stops[^1].Name,
            stops,
            geometry);
    }

    private static List<IReadOnlyList<RouteCoordinateDto>> ParseGeometry(
        JsonElement lineStrings)
    {
        var lines = new List<IReadOnlyList<RouteCoordinateDto>>();
        foreach (var lineString in lineStrings.EnumerateArray())
        {
            if (lineString.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(lineString.GetString()))
            {
                continue;
            }

            using var geometryDocument = JsonDocument.Parse(lineString.GetString()!);
            if (geometryDocument.RootElement.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var line in geometryDocument.RootElement.EnumerateArray())
            {
                if (line.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                var coordinates = new List<RouteCoordinateDto>();
                foreach (var point in line.EnumerateArray())
                {
                    if (point.ValueKind != JsonValueKind.Array ||
                        point.GetArrayLength() < 2 ||
                        !point[0].TryGetDouble(out var longitude) ||
                        !point[1].TryGetDouble(out var latitude) ||
                        !double.IsFinite(longitude) ||
                        !double.IsFinite(latitude) ||
                        longitude is < -180 or > 180 ||
                        latitude is < -90 or > 90)
                    {
                        continue;
                    }

                    coordinates.Add(new RouteCoordinateDto(longitude, latitude));
                }

                if (coordinates.Count >= 2)
                {
                    lines.Add(coordinates);
                }
            }
        }

        return lines;
    }

    private static JsonElement GetRequiredArray(JsonElement element, string propertyName)
    {
        if (element.TryGetProperty(propertyName, out var property) &&
            property.ValueKind == JsonValueKind.Array)
        {
            return property;
        }

        throw new InvalidDataException($"TfL route response is missing array '{propertyName}'.");
    }

    private static string? ReadString(JsonElement element, string propertyName)
    {
        if (element.TryGetProperty(propertyName, out var property) &&
            property.ValueKind == JsonValueKind.String)
        {
            return property.GetString()?.Trim();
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
