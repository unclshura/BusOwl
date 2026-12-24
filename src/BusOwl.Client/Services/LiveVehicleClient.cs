using System.Net.Http.Json;
using System.Text.Json;
using BusOwl.Contracts;

namespace BusOwl.Client.Services;

public sealed class LiveVehicleClient(HttpClient httpClient)
{
    private LiveVehicleFeedDto? _lastFeed;
    private string? _etag;

    public async Task<LiveVehicleFeedDto> GetVehiclesAsync(
        string routeId,
        string variantId,
        CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"api/vehicles/{Uri.EscapeDataString(routeId)}/{Uri.EscapeDataString(variantId)}");
        if (_etag is not null)
        {
            request.Headers.TryAddWithoutValidation("If-None-Match", _etag);
        }

        using var response = await httpClient.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.NotModified)
        {
            return _lastFeed
                   ?? throw new InvalidOperationException(
                       "The live vehicle endpoint returned 304 before a snapshot was received.");
        }

        response.EnsureSuccessStatusCode();

        var feed = await response.Content.ReadFromJsonAsync<LiveVehicleFeedDto>(
                       cancellationToken: cancellationToken)
                   ?? throw new JsonException("The live vehicle endpoint returned no response body.");
        _lastFeed = feed;
        _etag = response.Headers.ETag?.ToString();
        return feed;
    }
}
