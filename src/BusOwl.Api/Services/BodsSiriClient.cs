using System.Net.Http;
using Microsoft.Extensions.Configuration;

namespace BusOwl.Api.Services;

public sealed class BodsSiriClient(
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration) : IBodsVehicleFeedClient
{
    public const string HttpClientName = "BodsSiri";

    private const string BoundingBox = "51.3,51.6,-0.2,0.3";
    private const long MaximumResponseBytes = 10 * 1024 * 1024;

    public async Task<IReadOnlyList<BodsVehiclePosition>> GetPositionsAsync(
        CancellationToken cancellationToken = default)
    {
        var apiKey = configuration["Bods:ApiKey"];
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException("The BODS API key is not configured.");
        }

        var requestUri = "api/v1/datafeed/" +
            $"?boundingBox={Uri.EscapeDataString(BoundingBox)}" +
            "&operatorRef=TFLO" +
            $"&api_key={Uri.EscapeDataString(apiKey)}";

        using var client = httpClientFactory.CreateClient(HttpClientName);
        using var response = await client.GetAsync(
            requestUri,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        response.EnsureSuccessStatusCode();

        if (response.Content.Headers.ContentLength is > MaximumResponseBytes)
        {
            throw new InvalidDataException("The BODS vehicle feed exceeded its size limit.");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        return await BodsSiriParser.ParseAsync(stream, cancellationToken);
    }
}
