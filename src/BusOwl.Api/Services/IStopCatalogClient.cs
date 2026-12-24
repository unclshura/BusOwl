using BusOwl.Contracts;

namespace BusOwl.Api.Services;

public interface IStopCatalogClient
{
    Task<IReadOnlyList<BusStopDto>> SearchStopsAsync(
        double latitude,
        double longitude,
        int radiusMeters,
        CancellationToken cancellationToken = default);
}
