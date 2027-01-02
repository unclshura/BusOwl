using BusOwl.Contracts;

namespace BusOwl.Api.Services;

public interface IStopArrivalClient
{
    Task<IReadOnlyList<StopArrivalDto>> GetArrivalsAsync(
        string stopId,
        CancellationToken cancellationToken = default);
}
