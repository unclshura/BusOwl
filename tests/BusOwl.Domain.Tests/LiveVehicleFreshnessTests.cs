using BusOwl.Domain;

namespace BusOwl.Domain.Tests;

[TestClass]
public sealed class LiveVehicleFreshnessTests
{
    [TestMethod]
    public void IsStaleReturnsFalseWithinMaximumAge()
    {
        var recorded = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);
        var now = recorded.AddSeconds(29);

        Assert.IsFalse(LiveVehicleFreshness.IsStale(
            recorded,
            now,
            TimeSpan.FromSeconds(30)));
    }

    [TestMethod]
    public void IsStaleReturnsTrueAfterMaximumAge()
    {
        var recorded = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);
        var now = recorded.AddSeconds(31);

        Assert.IsTrue(LiveVehicleFreshness.IsStale(
            recorded,
            now,
            TimeSpan.FromSeconds(30)));
    }

    [TestMethod]
    public void IsStaleRejectsNegativeMaximumAge()
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            LiveVehicleFreshness.IsStale(
                DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow,
                TimeSpan.FromSeconds(-1)));
    }
}
