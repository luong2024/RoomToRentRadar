using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadarUnitTests.Domain;

/// <summary>
/// US08 / BR-ADDR-01..03 / ERD §4.1b: address catalog reference entities validate their own
/// shape (GSO code length, unit type whitelist, subdivision kind) and trim stored values.
/// </summary>
[TestFixture]
public class AddressCatalogEntitiesTests
{
    // ----------------------------------------------------------------- AddressProvince

    [Test]
    public void AddressProvince_WithValidValues_TrimsAndStores()
    {
        var province = new AddressProvince(
            " 19 ", " Tỉnh Thái Nguyên ", " Thái Nguyên ", " Province ", isActive: true, isListingSupported: true, sortOrder: 1);

        Assert.Multiple(() =>
        {
            Assert.That(province.Id, Is.EqualTo("19"));
            Assert.That(province.NameVi, Is.EqualTo("Tỉnh Thái Nguyên"));
            Assert.That(province.ShortNameVi, Is.EqualTo("Thái Nguyên"));
            Assert.That(province.UnitType, Is.EqualTo("Province"));
            Assert.That(province.IsActive, Is.True);
            Assert.That(province.IsListingSupported, Is.True);
            Assert.That(province.SortOrder, Is.EqualTo(1));
        });
    }

    [TestCase("", TestName = "AddressProvince_WithEmptyId_Throws")]
    [TestCase("   ", TestName = "AddressProvince_WithWhitespaceId_Throws")]
    [TestCase("1", TestName = "AddressProvince_WithOneDigitId_Throws")]
    [TestCase("199", TestName = "AddressProvince_WithThreeDigitId_Throws")]
    [TestCase("AB", TestName = "AddressProvince_WithLetterId_Throws")]
    [TestCase("1x", TestName = "AddressProvince_WithAlphaNumericId_Throws")]
    public void AddressProvince_WithInvalidId_Throws(string id)
    {
        Assert.Throws<DomainValidationException>(() =>
            new AddressProvince(id, "Tỉnh Thái Nguyên", "Thái Nguyên", "Province", true, true, 1));
    }

    [Test]
    public void AddressProvince_WithEmptyName_Throws()
    {
        Assert.Multiple(() =>
        {
            Assert.Throws<DomainValidationException>(() =>
                new AddressProvince("19", " ", "Thái Nguyên", "Province", true, true, 1));
            Assert.Throws<DomainValidationException>(() =>
                new AddressProvince("19", "Tỉnh Thái Nguyên", "", "Province", true, true, 1));
        });
    }

    [TestCase("District", TestName = "AddressProvince_WithInvalidUnitType_Throws")]
    [TestCase("province", TestName = "AddressProvince_WithLowercaseUnitType_Throws")]
    [TestCase("", TestName = "AddressProvince_WithEmptyUnitType_Throws")]
    public void AddressProvince_WithUnitTypeOutsideWhitelist_Throws(string unitType)
    {
        Assert.Throws<DomainValidationException>(() =>
            new AddressProvince("19", "Tỉnh Thái Nguyên", "Thái Nguyên", unitType, true, true, 1));
    }

    [Test]
    public void AddressProvince_WithNegativeSortOrder_Throws()
    {
        Assert.Throws<DomainValidationException>(() =>
            new AddressProvince("19", "Tỉnh Thái Nguyên", "Thái Nguyên", "Province", true, true, -1));
    }

    // ----------------------------------------------------------------- AddressWard

    [Test]
    public void AddressWard_WithValidValues_TrimsAndStores()
    {
        var ward = new AddressWard(
            " 05455 ", " 19 ", " Phường Quyết Thắng ", " Ward ", isActive: true, sortOrder: 1);

        Assert.Multiple(() =>
        {
            Assert.That(ward.Id, Is.EqualTo("05455"));
            Assert.That(ward.ProvinceId, Is.EqualTo("19"));
            Assert.That(ward.NameVi, Is.EqualTo("Phường Quyết Thắng"));
            Assert.That(ward.UnitType, Is.EqualTo("Ward"));
            Assert.That(ward.IsActive, Is.True);
            Assert.That(ward.SortOrder, Is.EqualTo(1));
        });
    }

    [TestCase("", TestName = "AddressWard_WithEmptyId_Throws")]
    [TestCase("   ", TestName = "AddressWard_WithWhitespaceId_Throws")]
    [TestCase("0545", TestName = "AddressWard_WithFourDigitId_Throws")]
    [TestCase("054556", TestName = "AddressWard_WithSixDigitId_Throws")]
    [TestCase("0545X", TestName = "AddressWard_WithAlphaNumericId_Throws")]
    [TestCase("ABCDE", TestName = "AddressWard_WithLetterId_Throws")]
    public void AddressWard_WithInvalidId_Throws(string id)
    {
        Assert.Throws<DomainValidationException>(() =>
            new AddressWard(id, "19", "Phường Quyết Thắng", "Ward", true, 1));
    }

    [TestCase("A9", TestName = "AddressWard_WithLetterProvinceId_Throws")]
    [TestCase("1", TestName = "AddressWard_WithOneDigitProvinceId_Throws")]
    [TestCase("190", TestName = "AddressWard_WithThreeDigitProvinceId_Throws")]
    public void AddressWard_WithInvalidProvinceId_Throws(string provinceId)
    {
        Assert.Throws<DomainValidationException>(() =>
            new AddressWard("05455", provinceId, "Phường Quyết Thắng", "Ward", true, 1));
    }

    [Test]
    public void AddressWard_WithEmptyProvinceOrName_Throws()
    {
        Assert.Multiple(() =>
        {
            Assert.Throws<DomainValidationException>(() =>
                new AddressWard("05455", " ", "Phường Quyết Thắng", "Ward", true, 1));
            Assert.Throws<DomainValidationException>(() =>
                new AddressWard("05455", "19", "", "Ward", true, 1));
        });
    }

    [TestCase("District", TestName = "AddressWard_WithInvalidUnitType_Throws")]
    [TestCase("ward", TestName = "AddressWard_WithLowercaseUnitType_Throws")]
    [TestCase("", TestName = "AddressWard_WithEmptyUnitType_Throws")]
    public void AddressWard_WithUnitTypeOutsideWhitelist_Throws(string unitType)
    {
        Assert.Throws<DomainValidationException>(() =>
            new AddressWard("05455", "19", "Phường Quyết Thắng", unitType, true, 1));
    }

    [Test]
    public void AddressWard_WithNegativeSortOrder_Throws()
    {
        Assert.Throws<DomainValidationException>(() =>
            new AddressWard("05455", "19", "Phường Quyết Thắng", "Ward", true, -1));
    }

    // ----------------------------------------------------------------- AddressHamlet

    [Test]
    public void AddressHamlet_WithValidValues_TrimsAndStores()
    {
        var hamlet = new AddressHamlet(
            " 05455-STR-Z115 ", " 05455 ", " Đường Z115 ", AddressSubdivisionKind.Street, isActive: true, sortOrder: 1);

        Assert.Multiple(() =>
        {
            Assert.That(hamlet.Id, Is.EqualTo("05455-STR-Z115"));
            Assert.That(hamlet.WardId, Is.EqualTo("05455"));
            Assert.That(hamlet.NameVi, Is.EqualTo("Đường Z115"));
            Assert.That(hamlet.Kind, Is.EqualTo(AddressSubdivisionKind.Street));
            Assert.That(hamlet.IsActive, Is.True);
            Assert.That(hamlet.SortOrder, Is.EqualTo(1));
        });
    }

    [TestCase("", TestName = "AddressHamlet_WithEmptyId_Throws")]
    [TestCase("   ", TestName = "AddressHamlet_WithWhitespaceId_Throws")]
    public void AddressHamlet_WithInvalidId_Throws(string id)
    {
        Assert.Throws<DomainValidationException>(() =>
            new AddressHamlet(id, "05455", "Đường Z115", AddressSubdivisionKind.Street, true, 1));
    }

    [Test]
    public void AddressHamlet_WithEmptyWardOrName_Throws()
    {
        Assert.Multiple(() =>
        {
            Assert.Throws<DomainValidationException>(() =>
                new AddressHamlet("05455-STR-Z115", " ", "Đường Z115", AddressSubdivisionKind.Street, true, 1));
            Assert.Throws<DomainValidationException>(() =>
                new AddressHamlet("05455-STR-Z115", "05455", "", AddressSubdivisionKind.Street, true, 1));
        });
    }

    [TestCase("0545X", TestName = "AddressHamlet_WithAlphaNumericWardId_Throws")]
    [TestCase("0545", TestName = "AddressHamlet_WithFourDigitWardId_Throws")]
    [TestCase("ABCDE", TestName = "AddressHamlet_WithLetterWardId_Throws")]
    public void AddressHamlet_WithInvalidWardId_Throws(string wardId)
    {
        Assert.Throws<DomainValidationException>(() =>
            new AddressHamlet("05455-STR-Z115", wardId, "Đường Z115", AddressSubdivisionKind.Street, true, 1));
    }

    [Test]
    public void AddressHamlet_WithInvalidKind_Throws()
    {
        Assert.Throws<DomainValidationException>(() =>
            new AddressHamlet("05455-STR-Z115", "05455", "Đường Z115", (AddressSubdivisionKind)99, true, 1));
    }

    [Test]
    public void AddressHamlet_WithNegativeSortOrder_Throws()
    {
        Assert.Throws<DomainValidationException>(() =>
            new AddressHamlet("05455-STR-Z115", "05455", "Đường Z115", AddressSubdivisionKind.Street, true, -1));
    }
}
