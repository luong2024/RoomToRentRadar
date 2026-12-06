using System.Globalization;
using RoomToRentRadar.Resources.Strings;

namespace RoomToRentRadarUnitTests;

[TestFixture]
public class ProfileLocalizationTests
{
    [TestCase("en")]
    [TestCase("vi")]
    public void ProfileLabels_AllKeysResolveForSupportedCultures(string cultureName)
    {
        var culture = CultureInfo.GetCultureInfo(cultureName);
        for (var i = 0; i < 33; i++)
        {
            var key = $"G4_Profile_{i}";
            Assert.That(AppResources.GetString(key, culture), Is.Not.EqualTo(key), key);
        }
    }

    [Test]
    public void ProfileTitle_UsesVietnameseTranslation()
    {
        Assert.That(AppResources.GetString("G4_Profile_0", CultureInfo.GetCultureInfo("vi")), Is.EqualTo("Hồ sơ"));
    }

    [TestCase("en")]
    [TestCase("vi")]
    public void RoomDetailLabels_AllKeysResolveForSupportedCultures(string cultureName)
    {
        var culture = CultureInfo.GetCultureInfo(cultureName);
        for (var i = 0; i < 22; i++)
        {
            var key = $"G4_Room_{i}";
            Assert.That(AppResources.GetString(key, culture), Is.Not.EqualTo(key), key);
        }
    }

    [TestCase("en")]
    [TestCase("vi")]
    public void ProfileMessages_AllKeysResolveForSupportedCultures(string cultureName)
    {
        var culture = CultureInfo.GetCultureInfo(cultureName);
        for (var i = 0; i < 16; i++)
        {
            var key = $"G4_ProfileStatus_{i}";
            Assert.That(AppResources.GetString(key, culture), Is.Not.EqualTo(key), key);
        }
    }

    [TestCase("en")]
    [TestCase("vi")]
    public void RoomDetailMessages_AllKeysResolveForSupportedCultures(string cultureName)
    {
        var culture = CultureInfo.GetCultureInfo(cultureName);
        for (var i = 0; i < 17; i++)
        {
            var key = $"G4_RoomStatus_{i}";
            Assert.That(AppResources.GetString(key, culture), Is.Not.EqualTo(key), key);
        }
    }

    [TestCase("en")]
    [TestCase("vi")]
    public void RoomDialogs_AllKeysResolveForSupportedCultures(string cultureName)
    {
        var culture = CultureInfo.GetCultureInfo(cultureName);
        for (var i = 0; i < 11; i++)
        {
            var key = $"RoomDialog_{i}";
            Assert.That(AppResources.GetString(key, culture), Is.Not.EqualTo(key), key);
        }
    }

    [TestCase("en")]
    [TestCase("vi")]
    public void RoomMap_AllKeysResolveForSupportedCultures(string cultureName)
    {
        var culture = CultureInfo.GetCultureInfo(cultureName);
        for (var i = 0; i < 9; i++)
        {
            var key = $"RoomMap_{i}";
            Assert.That(AppResources.GetString(key, culture), Is.Not.EqualTo(key), key);
        }
    }
}
