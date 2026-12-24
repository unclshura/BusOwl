using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace BusOwl.Api.Services;

public static class BodsSiriParser
{
    private const long MaximumDocumentCharacters = 20_000_000;

    public static async Task<IReadOnlyList<BodsVehiclePosition>> ParseAsync(
        Stream stream,
        CancellationToken cancellationToken = default)
    {
        var settings = new XmlReaderSettings
        {
            Async = true,
            DtdProcessing = DtdProcessing.Prohibit,
            MaxCharactersInDocument = MaximumDocumentCharacters,
            XmlResolver = null
        };

        using var reader = XmlReader.Create(stream, settings);
        var document = await XDocument.LoadAsync(reader, LoadOptions.None, cancellationToken);
        var positions = new List<BodsVehiclePosition>();

        foreach (var activity in document.Descendants().Where(element =>
                     element.Name.LocalName == "VehicleActivity"))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var journey = activity.Descendants().FirstOrDefault(element =>
                element.Name.LocalName == "MonitoredVehicleJourney");
            if (journey is null)
            {
                continue;
            }

            var operatorRef = ChildValue(journey, "OperatorRef");
            var lineName = ChildValue(journey, "PublishedLineName");
            var vehicleId = ChildValue(journey, "VehicleRef");
            var recordedAtText = ChildValue(activity, "RecordedAtTime");
            var location = journey.Elements().FirstOrDefault(element =>
                element.Name.LocalName == "VehicleLocation");

            if (operatorRef is null ||
                lineName is null ||
                !string.Equals(operatorRef, "TFLO", StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(vehicleId) ||
                !TryParseTimestamp(recordedAtText, out var recordedAtUtc) ||
                !TryParseCoordinate(ChildValue(location, "Latitude"), -90, 90, out var latitude) ||
                !TryParseCoordinate(ChildValue(location, "Longitude"), -180, 180, out var longitude))
            {
                continue;
            }

            var bearing = TryParseCoordinate(
                ChildValue(journey, "Bearing"),
                0,
                360,
                out var parsedBearing)
                ? parsedBearing
                : (double?)null;

            var framedJourney = journey.Descendants().FirstOrDefault(element =>
                element.Name.LocalName is "DatedVehicleJourneyRef" or "VehicleJourneyRef");

            positions.Add(new BodsVehiclePosition(
                operatorRef,
                lineName,
                vehicleId,
                ChildValue(journey, "DestinationRef"),
                ChildValue(journey, "DestinationName"),
                ChildValue(journey, "DirectionRef"),
                framedJourney?.Value.Trim(),
                latitude,
                longitude,
                bearing,
                recordedAtUtc));
        }

        return positions;
    }

    private static string? ChildValue(XElement? element, string localName) =>
        element?.Elements()
            .FirstOrDefault(child => child.Name.LocalName == localName)?
            .Value.Trim();

    private static bool TryParseTimestamp(string? value, out DateTimeOffset timestamp) =>
        DateTimeOffset.TryParse(
            value,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out timestamp);

    private static bool TryParseCoordinate(
        string? value,
        double minimum,
        double maximum,
        out double coordinate)
    {
        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out coordinate) &&
            double.IsFinite(coordinate) &&
            coordinate >= minimum &&
            coordinate <= maximum;
    }
}
