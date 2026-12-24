using BusOwl.Contracts;

namespace BusOwl.Api.Services;

public interface IRouteCatalogClient
{
    Task<IReadOnlyList<RouteSearchResultDto>> SearchAsync(
        string query,
        CancellationToken cancellationToken = default);

    Task<RouteDetailsDto?> GetRouteAsync(
        string routeId,
        CancellationToken cancellationToken = default);
}
