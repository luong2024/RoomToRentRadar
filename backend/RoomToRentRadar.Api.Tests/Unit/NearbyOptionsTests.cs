using RoomToRentRadar.Ports.Models.Nearby;

namespace RoomToRentRadar.Api.Tests.Unit;

[TestFixture]
public sealed class NearbyOptionsTests
{
    [TestCase(null, null, false, "osm")]
    [TestCase(null, "", false, "osm")]
    [TestCase(null, "api-key", true, "google")]
    [TestCase("", null, false, "osm")]
    [TestCase("", "api-key", true, "google")]
    [TestCase("auto", null, false, "osm")]
    [TestCase("auto", "", false, "osm")]
    [TestCase("auto", "api-key", true, "google")]
    [TestCase(" AUTO ", "api-key", true, "google")]
    [TestCase(" AUTO ", null, false, "osm")]
    [TestCase("google", null, true, "google")]
    [TestCase("google", "", true, "google")]
    [TestCase("Google", "api-key", true, "google")]
    [TestCase("osm", "api-key", false, "osm")]
    [TestCase(" OSM ", "api-key", false, "osm")]
    [TestCase("unknown", null, false, "osm")]
    [TestCase("unknown", "api-key", true, "google")]
    public void UsesGoogleProvider_ProviderAndKeyCombination_ResolvesExpectedProvider(
        string? provider,
        string? placesApiKey,
        bool expectsGoogle,
        string expectedProviderKey)
    {
        var options = new NearbyOptions
        {
            Provider = provider!,
            PlacesApiKey = placesApiKey
        };

        Assert.Multiple(() =>
        {
            Assert.That(options.UsesGoogleProvider, Is.EqualTo(expectsGoogle));
            Assert.That(options.ProviderKey, Is.EqualTo(expectedProviderKey));
        });
    }

    [Test]
    public void ResolvedAttribution_GoogleProvider_UsesGoogleAttribution()
    {
        var options = new NearbyOptions
        {
            PlacesApiKey = "api-key",
            Attribution = "Powered by Google",
            OsmAttribution = "custom OSM attribution"
        };

        Assert.That(options.ResolvedAttribution, Is.EqualTo("Powered by Google"));
    }

    [Test]
    public void ResolvedAttribution_OsmProvider_UsesOsmAttribution()
    {
        var options = new NearbyOptions
        {
            PlacesApiKey = "",
            Attribution = "Powered by Google",
            OsmAttribution = "custom OSM attribution"
        };

        Assert.That(options.ResolvedAttribution, Is.EqualTo("custom OSM attribution"));
    }

    [Test]
    public void Defaults_KeylessConfiguration_SelectsOsmProvider()
    {
        var options = new NearbyOptions();

        Assert.Multiple(() =>
        {
            Assert.That(options.Provider, Is.EqualTo("auto"));
            Assert.That(options.UsesGoogleProvider, Is.False);
            Assert.That(options.ProviderKey, Is.EqualTo("osm"));
            Assert.That(options.OverpassApiBaseUrl, Is.EqualTo(
                "https://maps.mail.ru/osm/tools/overpass/api/interpreter"));
            Assert.That(options.OsmAttribution, Is.EqualTo("© OpenStreetMap contributors"));
            Assert.That(options.ResolvedAttribution, Is.EqualTo("© OpenStreetMap contributors"));
        });
    }
}
