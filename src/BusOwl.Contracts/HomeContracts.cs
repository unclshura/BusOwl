namespace BusOwl.Contracts;

public sealed record BusStopDto(
    string StopId,
    string Name,
    double Latitude,
    double Longitude,
    double DistanceMeters,
    IReadOnlyList<string> LineIds);

public sealed record StopSearchResponseDto(
    double Latitude,
    double Longitude,
    int RadiusMeters,
    IReadOnlyList<BusStopDto> Stops);

public sealed record StopArrivalDto(
    string RouteId,
    string RouteName,
    string Destination,
    string Direction,
    DateTimeOffset? ExpectedArrival,
    int? TimeToStationSeconds);

public sealed record HomeViewDto(
    double CurrentLatitude,
    double CurrentLongitude,
    int CurrentRadiusMeters,
    double HomeLatitude,
    double HomeLongitude,
    int HomeRadiusMeters,
    IReadOnlyList<BusStopDto> CurrentStops,
    IReadOnlyList<BusStopDto> HomeStops,
    IReadOnlyList<string> MatchedRouteIds,
    IReadOnlyList<RouteDetailsDto> Routes,
    IReadOnlyList<LiveVehicleDto> Vehicles,
    DateTimeOffset? FetchedAtUtc,
    bool IsVehicleFeedAvailable,
    string? Message);
