using System.Net;
using BusOwl.Api.Services;
using BusOwl.Contracts;
using BusOwl.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace BusOwl.Api.Tests;

[TestClass]
public sealed class HealthEndpointTests
{
    [TestMethod]
    public async Task HealthEndpointsReturnSuccess()
    {
        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => builder.UseEnvironment("Development"));
        using var client = factory.CreateClient();

        using var live = await client.GetAsync("/health/live");
        using var ready = await client.GetAsync("/health/ready");

        Assert.AreEqual(HttpStatusCode.OK, live.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, ready.StatusCode);
    }

    [TestMethod]
    public async Task VehicleEndpointReturnsNotModifiedForMatchingEntityTag()
    {
        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Testing");
                builder.ConfigureTestServices(services =>
                {
                    services.RemoveAll<IRouteCatalogClient>();
                    services.AddSingleton<IRouteCatalogClient>(new StubRouteCatalogClient());
                    services.RemoveAll<ILiveVehicleService>();
                    services.AddSingleton<ILiveVehicleService>(new StubLiveVehicleService());
                });
            });
        using var client = factory.CreateClient();

        using var firstResponse = await client.GetAsync("/api/vehicles/42/inbound");
        Assert.AreEqual(HttpStatusCode.OK, firstResponse.StatusCode);
        Assert.IsNotNull(firstResponse.Headers.ETag);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/vehicles/42/inbound");
        request.Headers.IfNoneMatch.Add(firstResponse.Headers.ETag);
        using var secondResponse = await client.SendAsync(request);

        Assert.AreEqual(HttpStatusCode.NotModified, secondResponse.StatusCode);

        using var anotherRouteResponse = await client.GetAsync("/api/vehicles/17/inbound");
        Assert.AreEqual(HttpStatusCode.OK, anotherRouteResponse.StatusCode);
    }

    private sealed class StubRouteCatalogClient : IRouteCatalogClient
    {
        public Task<IReadOnlyList<RouteSearchResultDto>> SearchAsync(
            string query,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<RouteSearchResultDto>>([]);

        public Task<RouteDetailsDto?> GetRouteAsync(
            string routeId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<RouteDetailsDto?>(new RouteDetailsDto(
                routeId,
                routeId,
                [
                    CreateVariant(routeId, "inbound", "Inbound terminal"),
                    CreateVariant(routeId, "outbound", "Outbound terminal")
                ]));

        private static RouteVariantDto CreateVariant(
            string routeId,
            string variantId,
            string destination) =>
            new(
                routeId,
                variantId,
                variantId,
                destination,
                [
                    new RouteStopDto("origin", "Origin", 1, 51.4, 0.02),
                    new RouteStopDto($"{routeId}-{variantId}", destination, 2, 51.41, 0.03)
                ],
                []);
    }

    private sealed class StubLiveVehicleService : ILiveVehicleService
    {
        public Task<LiveVehicleFeedDto> GetVehiclesAsync(
            RouteDetailsDto route,
            string variantId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new LiveVehicleFeedDto(
                new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero),
                true,
                null,
                []));
    }

}
