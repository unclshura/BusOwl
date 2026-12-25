using System.Net;
using System.Text;
using BusOwl.Api.Services;
using Microsoft.Extensions.Caching.Memory;

namespace BusOwl.Api.Tests;

[TestClass]
public sealed class TflStopCatalogClientTests
{
    private static readonly string[] ExpectedLineIds = ["17", "42"];

    [TestMethod]
    public async Task SearchStopsAsyncRequestsTfLStopPointAndFiltersBusStops()
    {
        var requests = new List<string>();
        using var httpClient = CreateClient((request, _) =>
        {
            requests.Add(request.RequestUri!.PathAndQuery);
            return Task.FromResult(JsonResponse(
                """
                {
                  "stopPoints": [
                    {
                      "id": "FAR",
                      "commonName": "Far Stop",
                      "lat": 51.51,
                      "lon": 0,
                      "modes": ["bus"],
                      "lines": [{ "id": "42" }]
                    },
                    {
                      "id": "NEAR-B",
                      "commonName": "Near B",
                      "lat": 51.5005,
                      "lon": 0,
                      "modes": ["bus"],
                      "lines": [{ "id": "17" }, { "id": "42" }]
                    },
                    {
                      "id": "NEAR-A",
                      "commonName": "Near A",
                      "lat": 51.5002,
                      "lon": 0,
                      "modes": ["bus"],
                      "lines": [{ "id": "N42" }]
                    },
                    {
                      "id": "NEAR-B",
                      "commonName": "Duplicate Near B",
                      "lat": 51.5005,
                      "lon": 0,
                      "modes": ["bus"],
                      "lines": [{ "id": "42" }]
                    },
                    {
                      "id": "RAIL",
                      "commonName": "Rail Stop",
                      "lat": 51.5,
                      "lon": 0,
                      "modes": ["rail"],
                      "lines": [{ "id": "42" }]
                    },
                    {
                      "id": "NO-LINES",
                      "commonName": "No Lines",
                      "lat": 51.5,
                      "lon": 0,
                      "modes": ["bus"],
                      "lines": []
                    }
                  ]
                }
                """));
        });
        using var cache = new MemoryCache(new MemoryCacheOptions());
        using var metrics = new BusOwlMetrics();
        var client = new TflStopCatalogClient(httpClient, cache, metrics);

        var stops = await client.SearchStopsAsync(51.5, 0, 100);

        Assert.AreEqual(2, stops.Count);
        Assert.AreEqual("NEAR-A", stops[0].StopId);
        Assert.AreEqual("NEAR-B", stops[1].StopId);
        CollectionAssert.AreEquivalent(ExpectedLineIds, stops[1].LineIds.ToArray());
        Assert.IsTrue(stops.All(stop => stop.DistanceMeters <= 100));
        Assert.AreEqual(
            "/StopPoint?lat=51.500000&lon=0.000000&radius=100&stopTypes=NaptanPublicBusCoachTram&modes=bus",
            requests.Single());
    }

    [TestMethod]
    public async Task SearchStopsAsyncCachesRepeatedSearches()
    {
        var requestCount = 0;
        using var httpClient = CreateClient((_, _) =>
        {
            requestCount++;
            return Task.FromResult(JsonResponse(
                """
                {
                  "stopPoints": [
                    {
                      "id": "STOP",
                      "commonName": "Central",
                      "lat": 51.5,
                      "lon": 0,
                      "modes": ["bus"],
                      "lines": [{ "id": "42" }]
                    }
                  ]
                }
                """));
        });
        using var cache = new MemoryCache(new MemoryCacheOptions());
        using var metrics = new BusOwlMetrics();
        var client = new TflStopCatalogClient(httpClient, cache, metrics);

        var first = await client.SearchStopsAsync(51.5, 0, 250);
        var second = await client.SearchStopsAsync(51.5, 0, 250);

        Assert.AreEqual(1, requestCount);
        Assert.AreEqual(first.Count, second.Count);
        Assert.AreEqual("STOP", second[0].StopId);
    }

    [TestMethod]
    public async Task SearchStopsAsyncRejectsInvalidArgumentsWithoutSendingRequests()
    {
        var requestCount = 0;
        using var httpClient = CreateClient((_, _) =>
        {
            requestCount++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
        });
        using var cache = new MemoryCache(new MemoryCacheOptions());
        using var metrics = new BusOwlMetrics();
        var client = new TflStopCatalogClient(httpClient, cache, metrics);

        await Assert.ThrowsExactlyAsync<ArgumentOutOfRangeException>(() =>
            client.SearchStopsAsync(91, 0, 100));
        await Assert.ThrowsExactlyAsync<ArgumentOutOfRangeException>(() =>
            client.SearchStopsAsync(51.5, 0, 1001));
        Assert.AreEqual(0, requestCount);
    }

    private static HttpClient CreateClient(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> sendAsync) =>
        new(new StubHttpMessageHandler(sendAsync))
        {
            BaseAddress = new Uri("https://api.tfl.gov.uk/")
        };

    private static HttpResponseMessage JsonResponse(string json) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> sendAsync)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            sendAsync(request, cancellationToken);
    }
}
