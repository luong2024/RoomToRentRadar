using RoomToRentRadar.Services.Maps.Core;

namespace RoomToRentRadarUnitTests.Services.Maps;

[TestFixture]
public class MapTileSettingsTests
{
    [Test]
    public void MapTileSettings_Defaults_ComplyWithOsmfPolicy()
    {
        using var request = new HttpRequestMessage();

        Assert.Multiple(() =>
        {
            Assert.That(MapTileSettings.UrlTemplate, Is.EqualTo("https://tile.openstreetmap.org/{z}/{x}/{y}.png"));
            Assert.That(MapTileSettings.UserAgent, Does.StartWith("RoomToRentRadar/"));
            Assert.That(() => request.Headers.UserAgent.ParseAdd(MapTileSettings.UserAgent), Throws.Nothing);
            Assert.That(MapTileSettings.Attribution, Is.EqualTo("© OpenStreetMap contributors"));
            Assert.That(MapTileSettings.AttributionUrl, Is.EqualTo("https://www.openstreetmap.org/copyright"));
            Assert.That(MapTileSettings.CacheAge, Is.EqualTo(TimeSpan.FromDays(7)));
            Assert.That(MapTileSettings.MaxCacheBytes, Is.EqualTo(50 * 1024 * 1024));
            Assert.That(MapTileSettings.MaxRetryAttempts, Is.InRange(1, 2));
        });
    }

    [Test]
    public void MapTileOptions_ForAppCache_UsesTheSharedSettingsAndTileFolder()
    {
        var options = MapTileOptions.ForAppCache("app-cache");

        Assert.Multiple(() =>
        {
            Assert.That(options.CacheDirectory, Is.EqualTo(Path.Combine("app-cache", MapTileSettings.CacheFolder)));
            Assert.That(options.UrlTemplate, Is.EqualTo(MapTileSettings.UrlTemplate));
            Assert.That(options.UserAgent, Is.EqualTo(MapTileSettings.UserAgent));
            Assert.That(options.Attribution, Is.EqualTo(MapTileSettings.Attribution));
            Assert.That(options.AttributionUrl, Is.EqualTo(MapTileSettings.AttributionUrl));
            Assert.That(options.RouteAttribution, Is.EqualTo(MapTileSettings.RouteAttribution));
            Assert.That(options.CacheAge, Is.EqualTo(MapTileSettings.CacheAge));
            Assert.That(options.MaxCacheBytes, Is.EqualTo(MapTileSettings.MaxCacheBytes));
            Assert.That(options.HttpTimeout, Is.EqualTo(MapTileSettings.HttpTimeout));
        });
    }
}
