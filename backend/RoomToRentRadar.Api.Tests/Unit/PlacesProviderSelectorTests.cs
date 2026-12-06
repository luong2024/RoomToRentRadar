using RoomToRentRadar.Infrastructure.Places;

namespace RoomToRentRadar.Api.Tests.Unit;

[TestFixture]
public sealed class PlacesProviderSelectorTests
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
        var usesGoogle = PlacesProviderSelector.UsesGoogleProvider(provider, placesApiKey);

        Assert.Multiple(() =>
        {
            Assert.That(usesGoogle, Is.EqualTo(expectsGoogle));
            Assert.That(PlacesProviderSelector.ProviderKey(usesGoogle), Is.EqualTo(expectedProviderKey));
        });
    }

    [Test]
    public void Defaults_KeylessConfiguration_SelectsOsmProvider()
    {
        Assert.Multiple(() =>
        {
            Assert.That(PlacesProviderSelector.UsesGoogleProvider("auto", null), Is.False);
            Assert.That(PlacesProviderSelector.ProviderKey(false), Is.EqualTo("osm"));
            Assert.That(OsmOverpassOptions.DefaultBaseUrl, Is.EqualTo(
                "https://maps.mail.ru/osm/tools/overpass/api/interpreter"));
            Assert.That(GooglePlacesOptions.DefaultBaseUrl, Is.EqualTo("https://places.googleapis.com/"));
        });
    }
}
