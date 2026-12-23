using RoomToRentRadar.Adapters.Outbound.AdministrativeDivisions;

namespace RoomToRentRadar.Adapters.Tests.AdministrativeDivisions;

[TestFixture]
public sealed class VietnamAdministrativeDivisionCatalogTests
{
    [Test]
    public void Catalog_LoadsPost2025DatasetWith34ProvincesAnd3321Wards()
    {
        var catalog = new VietnamAdministrativeDivisionCatalog();

        Assert.Multiple(() =>
        {
            Assert.That(catalog.DatasetVersion, Is.EqualTo("2025.07.01"));
            Assert.That(catalog.EffectiveDate, Is.EqualTo(new DateOnly(2025, 7, 1)));
            Assert.That(catalog.ProvinceCount, Is.EqualTo(34));
            Assert.That(catalog.WardCount, Is.EqualTo(3321));
        });
    }

    [Test]
    public void TryResolve_ValidProvinceAndWard_PreservesLeadingZerosAndResolvesNames()
    {
        var catalog = new VietnamAdministrativeDivisionCatalog();

        var foundHanoi = catalog.TryResolve("01", "00004", out var hanoiWard);
        var foundThaiNguyen = catalog.TryResolve("19", "01840", out var thaiNguyenWard);

        Assert.Multiple(() =>
        {
            Assert.That(foundHanoi, Is.True);
            Assert.That(hanoiWard.ProvinceCode, Is.EqualTo("01"));
            Assert.That(hanoiWard.WardCode, Is.EqualTo("00004"));
            Assert.That(hanoiWard.ProvinceName, Does.Contain("Hà Nội"));
            Assert.That(hanoiWard.WardName, Is.Not.Empty);

            Assert.That(foundThaiNguyen, Is.True);
            Assert.That(thaiNguyenWard.ProvinceCode, Is.EqualTo("19"));
            Assert.That(thaiNguyenWard.WardCode, Is.EqualTo("01840"));
            Assert.That(thaiNguyenWard.ProvinceName, Does.Contain("Thái Nguyên"));
        });
    }

    [Test]
    public void TryResolve_WardBelongingToDifferentProvinceOrUnknownCodes_ReturnsFalse()
    {
        var catalog = new VietnamAdministrativeDivisionCatalog();

        Assert.Multiple(() =>
        {
            // Ward 00004 belongs to Hanoi ("01"), not Thai Nguyen ("19").
            Assert.That(catalog.TryResolve("19", "00004", out _), Is.False);
            Assert.That(catalog.TryResolve("99", "00004", out _), Is.False);
            Assert.That(catalog.TryResolve("01", "99999", out _), Is.False);
            Assert.That(catalog.TryResolve("1", "00004", out _), Is.False);
            Assert.That(catalog.TryResolve(null, "00004", out _), Is.False);
        });
    }
}
