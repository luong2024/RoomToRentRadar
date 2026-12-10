using NUnit.Framework;
using RoomToRentRadar.Services.RoomListings;

namespace RoomToRentRadarUnitTests.Features.RoomListings;

[TestFixture]
public sealed class VietnamAdministrativeDivisionServiceTests
{
    [Test]
    public async Task EmbeddedDataset_Loads34ProvincesAndPreservesLeadingZeroCodes()
    {
        var service = new VietnamAdministrativeDivisionService();

        var provinces = await service.GetProvincesAsync();

        Assert.Multiple(() =>
        {
            Assert.That(service.DatasetVersion, Is.Not.Null.And.Not.Empty);
            Assert.That(provinces, Has.Count.EqualTo(34));
            Assert.That(provinces.Any(p => p.Code.StartsWith('0')), Is.True, "Leading zeros in province codes must be preserved as strings.");
        });

        var firstProvince = provinces[0];
        var wards = await service.GetWardsByProvinceAsync(firstProvince.Code);
        Assert.Multiple(() =>
        {
            Assert.That(wards, Is.Not.Empty);
            Assert.That(wards.All(w => w.ProvinceCode == firstProvince.Code), Is.True);
            Assert.That(service.IsWardInProvince(firstProvince.Code, wards[0].Code), Is.True);
            Assert.That(service.IsWardInProvince(provinces[1].Code, wards[0].Code), Is.False);
        });
    }
}
