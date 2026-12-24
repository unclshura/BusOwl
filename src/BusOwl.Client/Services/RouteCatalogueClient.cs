using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BusOwl.Contracts;

namespace BusOwl.Client.Services;

public sealed class RouteCatalogueClient(HttpClient httpClient)
{
    public async Task<IReadOnlyList<RouteSearchResultDto>> SearchAsync(
        string query,
        CancellationToken cancellationToken = default)
    {
        var routes = await httpClient.GetFromJsonAsync<List<RouteSearchResultDto>>(
            $"api/routes?query={Uri.EscapeDataString(query)}",
            cancellationToken);
        return routes
               ?? throw new JsonException("The route search endpoint returned no response body.");
    }

    public async Task<RouteDetailsDto?> GetRouteAsync(
        string routeId,
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync(
            $"api/routes/{Uri.EscapeDataString(routeId)}",
            cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<RouteDetailsDto>(
                   cancellationToken: cancellationToken)
               ?? throw new JsonException("The route details endpoint returned no response body.");
    }
}
