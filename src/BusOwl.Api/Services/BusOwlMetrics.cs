using System.Diagnostics.Metrics;

namespace BusOwl.Api.Services;

public sealed class BusOwlMetrics : IDisposable
{
    public const string MeterName = "BusOwl.Api";

    public const string OutcomeSuccess = "success";
    public const string OutcomeTimeout = "timeout";
    public const string OutcomeFailure = "failure";
    public const string OutcomeNotFound = "not_found";
    public const string OutcomeError = "error";

    public const string HomeOutcomeOk = "ok";
    public const string HomeOutcomeNoStops = "no_stops";
    public const string HomeOutcomeNoMatchedRoutes = "no_matched_routes";
    public const string HomeOutcomeRoutesUnavailable = "routes_unavailable";

    public const string TflRouteSearchOperation = "route_search";
    public const string TflRouteDetailsOperation = "route_details";
    public const string TflStopSearchOperation = "stop_search";
    public const string TflStopArrivalsOperation = "stop_arrivals";

    private readonly Meter _meter;
    private readonly Counter<long> _bodsFeedRefresh;
    private readonly Histogram<double> _bodsFeedRefreshDuration;
    private readonly Histogram<int> _bodsFeedPositionsReceived;
    private readonly Counter<long> _bodsVehicleVariantUnresolved;
    private readonly Counter<long> _tflRequests;
    private readonly Histogram<double> _tflRequestDuration;
    private readonly Counter<long> _tflCacheLookups;
    private readonly Counter<long> _homeRequests;
    private readonly Histogram<double> _homeRequestDuration;
    private readonly Histogram<int> _homeMatchedRoutes;
    private readonly Counter<long> _homeRouteFetchFailures;
    private readonly ObservableGauge<long> _bodsFeedLastSuccessTimestamp;
    private readonly ObservableGauge<int> _bodsFeedPositionsCached;

    private long _lastBodsFeedSuccessTimestampSeconds;
    private int _cachedBodsPositionCount;

    public BusOwlMetrics()
    {
        _meter = new Meter(MeterName);

        _bodsFeedRefresh = _meter.CreateCounter<long>(
            "busowl.bods.feed.refresh",
            description: "BODS vehicle feed refresh attempts by outcome.");
        _bodsFeedRefreshDuration = _meter.CreateHistogram<double>(
            "busowl.bods.feed.refresh.duration",
            unit: "s",
            description: "Duration of BODS vehicle feed refresh attempts.");
        _bodsFeedLastSuccessTimestamp = _meter.CreateObservableGauge(
            "busowl.bods.feed.last_success.timestamp",
            () => Interlocked.Read(ref _lastBodsFeedSuccessTimestampSeconds),
            unit: "s",
            description: "Unix timestamp of the last successful BODS vehicle feed refresh.");
        _bodsFeedPositionsReceived = _meter.CreateHistogram<int>(
            "busowl.bods.feed.positions.received",
            description: "Number of vehicle positions received from the BODS feed per refresh.");
        _bodsFeedPositionsCached = _meter.CreateObservableGauge(
            "busowl.bods.feed.positions.cached",
            () => Volatile.Read(ref _cachedBodsPositionCount),
            description: "Number of vehicle positions currently held in the BODS feed cache.");
        _bodsVehicleVariantUnresolved = _meter.CreateCounter<long>(
            "busowl.bods.vehicle.variant_unresolved",
            description: "BODS vehicle positions whose direction variant could not be resolved.");

        _tflRequests = _meter.CreateCounter<long>(
            "busowl.tfl.request",
            description: "TfL provider requests by operation and outcome.");
        _tflRequestDuration = _meter.CreateHistogram<double>(
            "busowl.tfl.request.duration",
            unit: "s",
            description: "Duration of TfL provider requests.");
        _tflCacheLookups = _meter.CreateCounter<long>(
            "busowl.tfl.cache.lookup",
            description: "TfL in-memory cache lookups by operation and result.");

        _homeRequests = _meter.CreateCounter<long>(
            "busowl.home.request",
            description: "Home view requests by outcome.");
        _homeRequestDuration = _meter.CreateHistogram<double>(
            "busowl.home.request.duration",
            unit: "s",
            description: "Duration of home view requests.");
        _homeMatchedRoutes = _meter.CreateHistogram<int>(
            "busowl.home.matched_routes",
            description: "Number of routes matched between current and home stops.");
        _homeRouteFetchFailures = _meter.CreateCounter<long>(
            "busowl.home.route_fetch_failures",
            description: "Matched routes whose details could not be loaded while building the home view.");
    }

    public void RecordBodsFeedRefresh(string outcome, TimeSpan duration)
    {
        _bodsFeedRefresh.Add(1, new KeyValuePair<string, object?>("outcome", outcome));
        _bodsFeedRefreshDuration.Record(duration.TotalSeconds);
    }

    public void RecordBodsFeedRefreshSuccess(
        DateTimeOffset fetchedAtUtc,
        int receivedPositions,
        int cachedPositions)
    {
        Interlocked.Exchange(
            ref _lastBodsFeedSuccessTimestampSeconds,
            fetchedAtUtc.ToUnixTimeSeconds());
        Volatile.Write(ref _cachedBodsPositionCount, cachedPositions);
        _bodsFeedPositionsReceived.Record(receivedPositions);
    }

    public void RecordBodsVariantUnresolved() => _bodsVehicleVariantUnresolved.Add(1);

    public void RecordTflCacheLookup(string operation, bool cacheHit) =>
        _tflCacheLookups.Add(
            1,
            new KeyValuePair<string, object?>("operation", operation),
            new KeyValuePair<string, object?>("result", cacheHit ? "hit" : "miss"));

    public void RecordTflRequest(string operation, string outcome, TimeSpan duration)
    {
        _tflRequests.Add(
            1,
            new KeyValuePair<string, object?>("operation", operation),
            new KeyValuePair<string, object?>("outcome", outcome));
        _tflRequestDuration.Record(
            duration.TotalSeconds,
            new KeyValuePair<string, object?>("operation", operation),
            new KeyValuePair<string, object?>("outcome", outcome));
    }

    public void RecordHomeRequest(string outcome, TimeSpan duration, int matchedRoutes)
    {
        _homeRequests.Add(1, new KeyValuePair<string, object?>("outcome", outcome));
        _homeRequestDuration.Record(duration.TotalSeconds);
        _homeMatchedRoutes.Record(matchedRoutes);
    }

    public void RecordHomeRouteFetchFailure() => _homeRouteFetchFailures.Add(1);

    public void Dispose() => _meter.Dispose();
}
