using RoomToRentRadar.Ports.Models.Nearby;

namespace RoomToRentRadar.Api.Tests.Unit;

[TestFixture]
public sealed class NearbyOptionsTests
{
    [Test]
    public void Defaults_AreTheCrossProviderSettings()
    {
        var options = new NearbyOptions();

        Assert.Multiple(() =>
        {
            Assert.That(options.Provider, Is.EqualTo("auto"));
            Assert.That(options.CacheTtlDays, Is.EqualTo(30));
            Assert.That(options.StaleGraceHours, Is.EqualTo(24));
            Assert.That(options.RateLimitPerMinute, Is.EqualTo(30));
            Assert.That(options.DailyCallBudget, Is.EqualTo(500));
            Assert.That(options.Attribution, Is.EqualTo("Powered by Google"));
            Assert.That(options.OsmAttribution, Is.EqualTo("© OpenStreetMap contributors"));
        });
    }
}
