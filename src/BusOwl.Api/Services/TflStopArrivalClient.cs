using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using BusOwl.Contracts;
using Microsoft.Extensions.Caching.Memory;

namespace BusOwl.Api.Services;

public sealed class TflStopArrivalClient(
    HttpClient httpClient,
    IMemoryCache memoryCache,
    BusOwlMetrics metrics) : IStopArrivalClient
{
    private static readonly TimeSpan ArrivalsCacheDuration = TimeSpan.FromSeconds(15);

    public async Task<IReadOnlyList<StopArrivalDto>> GetArrivalsAsync(
        string stopId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(stopId) || stopId.Length > 40)
        {
            throw new ArgumentOutOfRangeException(nameof(stopId));
        }

        var normalizedStopId = stopId.Trim();
        var cacheKey = $"tfl-stop-arrivals:{normalizedStopId.ToUpperInvariant()}";
        if (memoryCache.TryGetValue(
                cacheKey,
                out IReadOnlyList<StopArrivalDto>? cached) &&
            cached is not null)
        {
            metrics.RecordTflCacheLookup(BusOwlMetrics.TflStopArrivalsOperation, cacheHit: true);
            return cached;
        }

        metrics.RecordTflCacheLookup(BusOwlMetrics.TflStopArrivalsOperation, cacheHit: false);
        var requestStartedAt = Stopwatch.GetTimestamp();
        try
        {
            using var response = await httpClient.GetAsync(
                $"StopPoint/{Uri.EscapeDataString(normalizedStopId)}/Arrivals",
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            response.EnsureSuccessStatusCode();

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(
                stream,
                cancellationToken: cancellationToken);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                throw new InvalidDataException("TfL stop arrivals response must be an array.");
            }

            var arrivals = new List<StopArrivalDto>();
            foreach (var arrival in document.RootElement.EnumerateArray())
            {
                var routeId = ReadString(arrival, "lineId");
                var direction = ReadDirection(arrival);
                var timeToStation = ReadTimeToStation(arrival);
                var expectedArrival = ReadExpectedArrival(arrival);
                if (!TflRouteCatalogClient.IsValidRouteId(routeId) ||
                    direction is null ||
                    (timeToStation is null && expectedArrival is null))
                {
                    continue;
                }

                arrivals.Add(new StopArrivalDto(
                    routeId!,
                    ReadString(arrival, "lineName") ?? routeId!,
                    ReadString(arrival, "destinationName") ?? "Destination unavailable",
                    direction,
                    expectedArrival,
                    timeToStation));
            }

            var orderedArrivals = arrivals
                .OrderBy(arrival => arrival.TimeToStationSeconds ?? int.MaxValue)
                .ThenBy(arrival => arrival.ExpectedArrival)
                .Take(50)
                .ToArray();
            memoryCache.Set(cacheKey, orderedArrivals, ArrivalsCacheDuration);
            metrics.RecordTflRequest(
                BusOwlMetrics.TflStopArrivalsOperation,
                BusOwlMetrics.OutcomeSuccess,
                Stopwatch.GetElapsedTime(requestStartedAt));
            return orderedArrivals;
        }
        catch
        {
            metrics.RecordTflRequest(
                BusOwlMetrics.TflStopArrivalsOperation,
                BusOwlMetrics.OutcomeError,
                Stopwatch.GetElapsedTime(requestStartedAt));
            throw;
        }
    }

    private static string? ReadDirection(JsonElement arrival)
    {
        var direction = ReadString(arrival, "direction");
        return direction?.ToLowerInvariant() is "inbound" or "outbound"
            ? direction.ToLowerInvariant()
            : null;
    }

    private static int? ReadTimeToStation(JsonElement arrival) =>
        arrival.TryGetProperty("timeToStation", out var property) &&
        property.ValueKind == JsonValueKind.Number &&
        property.TryGetInt32(out var seconds) &&
        seconds >= 0
            ? seconds
            : null;

    private static DateTimeOffset? ReadExpectedArrival(JsonElement arrival)
    {
        var value = ReadString(arrival, "expectedArrival");
        return DateTimeOffset.TryParse(
            value,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal,
            out var expectedArrival)
                ? expectedArrival
                : null;
    }

    private static string? ReadString(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var property) ||
            property.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var value = property.GetString()?.Trim();
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }
}
