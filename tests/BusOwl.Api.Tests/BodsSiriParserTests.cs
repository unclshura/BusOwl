using BusOwl.Api.Services;

namespace BusOwl.Api.Tests;

[TestClass]
public sealed class BodsSiriParserTests
{
    [TestMethod]
    public async Task ParseAsyncKeepsValidTfloVehicleCoordinatesAndSourceMetadata()
    {
        var fixturePath = Path.Combine(
            AppContext.BaseDirectory,
            "TestData",
            "siri-vm-vehicles.xml");
        await using var stream = File.OpenRead(fixturePath);

        var positions = await BodsSiriParser.ParseAsync(stream);

        Assert.AreEqual(2, positions.Count);
        var inbound = positions.Single(position => position.VehicleId == "FIXTURE-INBOUND");
        Assert.AreEqual("STOP-B", inbound.DestinationRef);
        Assert.AreEqual("1", inbound.DirectionRef);
        Assert.AreEqual("FIXTURE-TRIP-IN", inbound.TripId);
        Assert.AreEqual(51.401234, inbound.Latitude, 0.000001);
        Assert.AreEqual(0.012345, inbound.Longitude, 0.000001);
        Assert.AreEqual(45, inbound.BearingDegrees);
    }

    [TestMethod]
    public async Task ParseAsyncPreservesPublishedLineNameForOtherTfloRoutes()
    {
        const string xml = """
            <Siri xmlns="http://www.siri.org.uk/siri">
              <ServiceDelivery>
                <VehicleMonitoringDelivery>
                  <VehicleActivity>
                    <RecordedAtTime>2026-12-20T11:50:00Z</RecordedAtTime>
                    <MonitoredVehicleJourney>
                      <PublishedLineName>42</PublishedLineName>
                      <OperatorRef>TFLO</OperatorRef>
                      <DestinationName>South Terminal</DestinationName>
                      <VehicleLocation>
                        <Longitude>0.02</Longitude>
                        <Latitude>51.4</Latitude>
                      </VehicleLocation>
                      <VehicleRef>FIXTURE-OTHER-ROUTE</VehicleRef>
                    </MonitoredVehicleJourney>
                  </VehicleActivity>
                </VehicleMonitoringDelivery>
              </ServiceDelivery>
            </Siri>
            """;
        await using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(xml));

        var positions = await BodsSiriParser.ParseAsync(stream);

        var position = positions.Single();
        Assert.AreEqual("42", position.PublishedLineName);
        Assert.AreEqual("FIXTURE-OTHER-ROUTE", position.VehicleId);
    }
}
