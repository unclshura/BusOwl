using BusOwl.Contracts;

namespace BusOwl.Domain;

public interface IRouteRepository
{
    Task<IReadOnlyList<RouteVariantDto>> SearchAsync(
        string query,
        CancellationToken cancellationToken = default);
}

public interface ILiveVehicleService
{
    Task<LiveVehicleFeedDto> GetVehiclesAsync(
        RouteDetailsDto route,
        string variantId,
        CancellationToken cancellationToken = default);

    Task<LiveVehicleFeedDto> GetVehiclesForRouteAsync(
        RouteDetailsDto route,
        string selectedVariantId,
        CancellationToken cancellationToken = default);
}

public static class LiveVehicleFreshness
{
    public static bool IsStale(
        DateTimeOffset recordedAtUtc,
        DateTimeOffset nowUtc,
        TimeSpan maxAge)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxAge, TimeSpan.Zero);

        return nowUtc - recordedAtUtc > maxAge;
    }
}
