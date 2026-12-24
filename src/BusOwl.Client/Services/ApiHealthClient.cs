using System.Net.Http.Json;

namespace BusOwl.Client.Services;

public sealed class ApiHealthClient(HttpClient httpClient)
{
    public async Task<bool> IsReadyAsync(CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync(
            "health/ready",
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);

        return response.IsSuccessStatusCode;
    }
}
