namespace BusOwl.Domain;

public static class GeoDistance
{
    private const double EarthRadiusMeters = 6_371_000;

    public static double Meters(
        double firstLatitude,
        double firstLongitude,
        double secondLatitude,
        double secondLongitude)
    {
        if (!double.IsFinite(firstLatitude) ||
            !double.IsFinite(firstLongitude) ||
            !double.IsFinite(secondLatitude) ||
            !double.IsFinite(secondLongitude))
        {
            return double.NaN;
        }

        var firstLatitudeRadians = DegreesToRadians(firstLatitude);
        var secondLatitudeRadians = DegreesToRadians(secondLatitude);
        var latitudeDelta = secondLatitudeRadians - firstLatitudeRadians;
        var longitudeDelta = DegreesToRadians(secondLongitude - firstLongitude);

        var haversine =
            Math.Sin(latitudeDelta / 2) * Math.Sin(latitudeDelta / 2) +
            Math.Cos(firstLatitudeRadians) * Math.Cos(secondLatitudeRadians) *
            Math.Sin(longitudeDelta / 2) * Math.Sin(longitudeDelta / 2);
        var centralAngle = 2 * Math.Atan2(
            Math.Sqrt(haversine),
            Math.Sqrt(Math.Max(0, 1 - haversine)));

        return EarthRadiusMeters * centralAngle;
    }

    private static double DegreesToRadians(double degrees) => degrees * Math.PI / 180;
}

public static class HomeAreaRules
{
    public const int DefaultCurrentRadiusMeters = 100;
    public const int MinRadiusMeters = 25;
    public const int MaxCurrentRadiusMeters = 500;
    public const int MaxHomeRadiusMeters = 1000;

    public static bool IsValidLatitude(double latitude) =>
        double.IsFinite(latitude) && latitude is >= -90 and <= 90;

    public static bool IsValidLongitude(double longitude) =>
        double.IsFinite(longitude) && longitude is >= -180 and <= 180;

    public static bool IsValidCoordinate(double latitude, double longitude) =>
        IsValidLatitude(latitude) && IsValidLongitude(longitude);

    public static bool IsValidHomeRadius(int radiusMeters) =>
        radiusMeters is >= MinRadiusMeters and <= MaxHomeRadiusMeters;

    public static bool IsValidCurrentRadius(int radiusMeters) =>
        radiusMeters is >= MinRadiusMeters and <= MaxCurrentRadiusMeters;
}
