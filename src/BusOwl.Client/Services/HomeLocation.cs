namespace BusOwl.Client.Services;

public sealed record HomeStop(
    string StopId,
    string Name,
    double Latitude,
    double Longitude,
    IReadOnlyList<string> LineIds);

public sealed record HomeLocation(
    double Latitude,
    double Longitude,
    int RadiusMeters,
    IReadOnlyList<HomeStop> Stops);
