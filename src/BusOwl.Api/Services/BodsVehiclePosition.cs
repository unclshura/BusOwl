namespace BusOwl.Api.Services;

public sealed record BodsVehiclePosition(
    string OperatorRef,
    string PublishedLineName,
    string VehicleId,
    string? DestinationRef,
    string? Destination,
    string? DirectionRef,
    string? TripId,
    double Latitude,
    double Longitude,
    double? BearingDegrees,
    DateTimeOffset RecordedAtUtc);

public interface IBodsVehicleFeedClient
{
    Task<IReadOnlyList<BodsVehiclePosition>> GetPositionsAsync(
        CancellationToken cancellationToken = default);
}
