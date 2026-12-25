using System.Net;
using System.Text;
using BusOwl.Api.Services;
using Microsoft.Extensions.Caching.Memory;

namespace BusOwl.Api.Tests;

[TestClass]
public sealed class TflRouteCatalogClientTests
{
    private static readonly string[] ExpectedSearchPaths = ["/Line/Search/42?modes=bus"];
    private static readonly string[] ExpectedVariantPaths =
    [
        "/Line/42/Route/Sequence/inbound",
        "/Line/42/Route/Sequence/outbound"
    ];

    [TestMethod]
    public async Task SearchAsyncReturnsDistinctBusRoutesAndRequestsTfLSearch()
    {
        var requests = new List<string>();
        using var httpClient = CreateClient((request, _) =>
        {
            requests.Add(request.RequestUri!.PathAndQuery);
            return Task.FromResult(JsonResponse(
                """
                {
                  "searchMatches": [
                    { "lineId": "n42", "lineName": "N42", "mode": "bus" },
                    { "lineId": "42", "lineName": "42", "mode": "bus" },
                    { "lineId": "42", "lineName": "duplicate", "mode": "bus" },
                    { "lineId": "DLR", "lineName": "DLR", "mode": "dlr" }
                  ]
                }
                """));
        });
        using var cache = new MemoryCache(new MemoryCacheOptions());
        using var metrics = new BusOwlMetrics();
        var client = new TflRouteCatalogClient(httpClient, cache, metrics);

        var results = await client.SearchAsync(" 42 ");

        Assert.AreEqual(2, results.Count);
        Assert.AreEqual("42", results[0].RouteId);
        Assert.AreEqual("N42", results[1].Name);
        CollectionAssert.AreEqual(ExpectedSearchPaths, requests);
    }

    [TestMethod]
    public async Task GetRouteAsyncParsesDirectionsStopsAndLineGeometry()
    {
        var requests = new List<string>();
        using var httpClient = CreateClient((request, _) =>
        {
            var path = request.RequestUri!.AbsolutePath;
            requests.Add(path);
            return Task.FromResult(path.EndsWith("/inbound", StringComparison.Ordinal)
                ? JsonResponse(RouteSequence("inbound", "North Terminal", 0.076))
                : JsonResponse(RouteSequence("outbound", "South Terminal", 0.074)));
        });
        using var cache = new MemoryCache(new MemoryCacheOptions());
        using var metrics = new BusOwlMetrics();
        var client = new TflRouteCatalogClient(httpClient, cache, metrics);

        var route = await client.GetRouteAsync("42");

        Assert.IsNotNull(route);
        Assert.AreEqual("42", route.RouteId);
        Assert.AreEqual(2, route.Variants.Count);
        var inbound = route.Variants.Single(variant => variant.VariantId == "inbound");
        Assert.AreEqual("North Terminal", inbound.Destination);
        Assert.AreEqual(2, inbound.Stops.Count);
        Assert.AreEqual("STOP-A", inbound.Stops[0].StopId);
        Assert.AreEqual(51.389, inbound.Geometry[0][0].Latitude, 0.000001);
        Assert.AreEqual(0.074, inbound.Geometry[0][0].Longitude, 0.000001);
        CollectionAssert.AreEquivalent(ExpectedVariantPaths, requests);
    }

    [TestMethod]
    public async Task GetRouteAsyncRejectsInvalidIdsWithoutSendingRequests()
    {
        var requestCount = 0;
        using var httpClient = CreateClient((_, _) =>
        {
            requestCount++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });
        using var cache = new MemoryCache(new MemoryCacheOptions());
        using var metrics = new BusOwlMetrics();
        var client = new TflRouteCatalogClient(httpClient, cache, metrics);

        var route = await client.GetRouteAsync("../42");

        Assert.IsNull(route);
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

    private static string RouteSequence(string direction, string destination, double longitude) =>
        $$"""
        {
          "lineId": "42",
          "lineName": "42",
          "direction": "{{direction}}",
          "lineStrings": ["[[[0.074,51.389],[{{longitude}},51.391]]]"],
          "stopPointSequences": [
            {
              "stopPoint": [
                { "id": "STOP-A", "name": "Central Station", "lat": 51.389, "lon": 0.074 },
                { "id": "STOP-B", "name": "{{destination}}", "lat": 51.391, "lon": {{longitude}} }
              ]
            }
          ]
        }
        """;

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
