using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using BusOwl.Contracts;

namespace BusOwl.Client.Services;

public sealed class HomeClient(HttpClient httpClient)
{
    public async Task<StopSearchResponseDto> SearchStopsAsync(
        double latitude,
        double longitude,
        int radiusMeters,
        CancellationToken cancellationToken = default)
    {
        var requestUri = string.Create(
            CultureInfo.InvariantCulture,
            $"api/stops?lat={latitude:F6}&lon={longitude:F6}&radius={radiusMeters}");
        return await httpClient.GetFromJsonAsync<StopSearchResponseDto>(
                   requestUri,
                   cancellationToken)
               ?? throw new JsonException("The stop search endpoint returned no response body.");
    }

    public async Task<IReadOnlyList<StopArrivalDto>> GetStopArrivalsAsync(
        string stopId,
        CancellationToken cancellationToken = default)
    {
        var arrivals = await httpClient.GetFromJsonAsync<List<StopArrivalDto>>(
            $"api/stops/{Uri.EscapeDataString(stopId)}/arrivals",
            cancellationToken);
        return arrivals
               ?? throw new JsonException("The stop arrivals endpoint returned no response body.");
    }

    public async Task<HomeViewDto> GetHomeViewAsync(
        double currentLatitude,
        double currentLongitude,
        int currentRadiusMeters,
        double homeLatitude,
        double homeLongitude,
        int homeRadiusMeters,
        CancellationToken cancellationToken = default)
    {
        var requestUri = string.Create(
            CultureInfo.InvariantCulture,
            $"api/home?lat={currentLatitude:F6}&lon={currentLongitude:F6}&radius={currentRadiusMeters}&homeLat={homeLatitude:F6}&homeLon={homeLongitude:F6}&homeRadius={homeRadiusMeters}");
        return await httpClient.GetFromJsonAsync<HomeViewDto>(
                   requestUri,
                   cancellationToken)
               ?? throw new JsonException("The home view endpoint returned no response body.");
    }
}
