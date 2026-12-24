using BusOwl.Domain;

namespace BusOwl.Domain.Tests;

[TestClass]
public sealed class GeoMathTests
{
    [TestMethod]
    public void MetersReturnsZeroForIdenticalCoordinates()
    {
        Assert.AreEqual(
            0,
            GeoDistance.Meters(51.5074, -0.1278, 51.5074, -0.1278),
            0.000001);
    }

    [TestMethod]
    public void MetersComputesShortDistances()
    {
        var distance = GeoDistance.Meters(51.5074, -0.1278, 51.5084, -0.1278);

        Assert.AreEqual(111.2, distance, 0.2);
    }

    [TestMethod]
    public void MetersReturnsNaNForNonFiniteInput()
    {
        Assert.IsTrue(double.IsNaN(GeoDistance.Meters(
            double.NaN,
            0,
            51.5,
            0)));
        Assert.IsTrue(double.IsNaN(GeoDistance.Meters(
            51.5,
            0,
            double.PositiveInfinity,
            0)));
    }

    [TestMethod]
    public void HomeAreaRulesValidateCoordinatesAndRadiusBounds()
    {
        Assert.IsTrue(HomeAreaRules.IsValidCoordinate(51.5, -0.12));
        Assert.IsFalse(HomeAreaRules.IsValidCoordinate(91, 0));
        Assert.IsFalse(HomeAreaRules.IsValidCoordinate(51.5, 181));
        Assert.IsFalse(HomeAreaRules.IsValidCoordinate(double.NaN, 0));

        Assert.AreEqual(100, HomeAreaRules.DefaultCurrentRadiusMeters);
        Assert.IsTrue(HomeAreaRules.IsValidCurrentRadius(25));
        Assert.IsTrue(HomeAreaRules.IsValidCurrentRadius(500));
        Assert.IsFalse(HomeAreaRules.IsValidCurrentRadius(24));
        Assert.IsFalse(HomeAreaRules.IsValidCurrentRadius(501));

        Assert.IsTrue(HomeAreaRules.IsValidHomeRadius(25));
        Assert.IsTrue(HomeAreaRules.IsValidHomeRadius(1000));
        Assert.IsFalse(HomeAreaRules.IsValidHomeRadius(24));
        Assert.IsFalse(HomeAreaRules.IsValidHomeRadius(1001));
    }
}
