using System.Net;
using System.Text;
using BusOwl.Api.Services;
using Microsoft.Extensions.Caching.Memory;

namespace BusOwl.Api.Tests;

[TestClass]
public sealed class TflStopArrivalClientTests
{
    [TestMethod]
    public async Task GetArrivalsAsyncParsesAndOrdersValidPredictions()
    {
        var requests = new List<string>();
        using var httpClient = CreateClient((request, _) =>
        {
            requests.Add(request.RequestUri!.PathAndQuery);
            return Task.FromResult(JsonResponse(
                """
                [
                  {
                    "lineId": "42",
                    "lineName": "42",
                    "direction": "outbound",
                    "destinationName": "East Dulwich",
                    "expectedArrival": "2027-01-02T09:10:00Z",
                    "timeToStation": 120
                  },
                  {
                    "lineId": "17",
                    "lineName": "17",
                    "direction": "inbound",
                    "destinationName": "Archway",
                    "expectedArrival": "2027-01-02T09:08:00Z",
                    "timeToStation": 60
                  },
                  {
                    "lineId": "12",
                    "lineName": "12",
                    "direction": "unknown",
                    "destinationName": "Invalid direction",
                    "expectedArrival": "2027-01-02T09:09:00Z",
                    "timeToStation": 90
                  }
                ]
                """));
        });
        using var cache = new MemoryCache(new MemoryCacheOptions());
        using var metrics = new BusOwlMetrics();
        var client = new TflStopArrivalClient(httpClient, cache, metrics);

        var arrivals = await client.GetArrivalsAsync("490008660N");

        Assert.AreEqual(2, arrivals.Count);
        Assert.AreEqual("17", arrivals[0].RouteId);
        Assert.AreEqual("inbound", arrivals[0].Direction);
        Assert.AreEqual(60, arrivals[0].TimeToStationSeconds);
        Assert.AreEqual("42", arrivals[1].RouteId);
        Assert.AreEqual(
            "/StopPoint/490008660N/Arrivals",
            requests.Single());
    }

    [TestMethod]
    public async Task GetArrivalsAsyncCachesShortLivedPredictions()
    {
        var requestCount = 0;
        using var httpClient = CreateClient((_, _) =>
        {
            requestCount++;
            return Task.FromResult(JsonResponse(
                """
                [
                  {
                    "lineId": "42",
                    "direction": "inbound",
                    "expectedArrival": "2027-01-02T09:10:00Z",
                    "timeToStation": 120
                  }
                ]
                """));
        });
        using var cache = new MemoryCache(new MemoryCacheOptions());
        using var metrics = new BusOwlMetrics();
        var client = new TflStopArrivalClient(httpClient, cache, metrics);

        await client.GetArrivalsAsync("STOP-1");
        await client.GetArrivalsAsync("stop-1");

        Assert.AreEqual(1, requestCount);
    }

    [TestMethod]
    public async Task GetArrivalsAsyncRejectsInvalidStopIdsWithoutRequest()
    {
        var requestCount = 0;
        using var httpClient = CreateClient((_, _) =>
        {
            requestCount++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
        });
        using var cache = new MemoryCache(new MemoryCacheOptions());
        using var metrics = new BusOwlMetrics();
        var client = new TflStopArrivalClient(httpClient, cache, metrics);

        await Assert.ThrowsExactlyAsync<ArgumentOutOfRangeException>(() =>
            client.GetArrivalsAsync(" "));
        await Assert.ThrowsExactlyAsync<ArgumentOutOfRangeException>(() =>
            client.GetArrivalsAsync(new string('x', 41)));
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
