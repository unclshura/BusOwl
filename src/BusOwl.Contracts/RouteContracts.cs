namespace BusOwl.Contracts;

public sealed record RouteStopDto(
    string StopId,
    string Name,
    int Sequence,
    double Latitude,
    double Longitude);

public sealed record RouteSearchResultDto(
    string RouteId,
    string Name);

public sealed record RouteDetailsDto(
    string RouteId,
    string Name,
    IReadOnlyList<RouteVariantDto> Variants);

public sealed record RouteCoordinateDto(
    double Longitude,
    double Latitude);

public sealed record RouteVariantDto(
    string RouteId,
    string VariantId,
    string Direction,
    string Destination,
    IReadOnlyList<RouteStopDto> Stops,
    IReadOnlyList<IReadOnlyList<RouteCoordinateDto>> Geometry);

public sealed record LiveVehicleDto(
    string VehicleId,
    string RouteId,
    string VariantId,
    string? Destination,
    string? TripId,
    double? Latitude,
    double? Longitude,
    double? BearingDegrees,
    DateTimeOffset RecordedAtUtc,
    bool IsStale,
    string? Direction = null);

public sealed record LiveVehicleFeedDto(
    DateTimeOffset? FetchedAtUtc,
    bool IsAvailable,
    string? Message,
    IReadOnlyList<LiveVehicleDto> Vehicles);
