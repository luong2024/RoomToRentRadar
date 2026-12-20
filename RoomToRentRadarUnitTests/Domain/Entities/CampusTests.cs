using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadarUnitTests.Domain.Entities;

[TestFixture]
public class CampusTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 14, 8, 0, 0, DateTimeKind.Utc);

    [Test]
    public void Constructor_WithValidMasterData_InitializesDefaultsAndConcurrencyToken()
    {
        var campus = new Campus(
            id: " ICTU ",
            name: " Trường ĐH CNTT & TT ",
            shortName: " ICTU ",
            latitude: 21.5851,
            longitude: 105.8066,
            isDefault: true,
            sortOrder: 1,
            address: "  Quyết Thắng, Thái Nguyên  ",
            isCoordinatesVerified: true,
            updatedAtUtc: FixedNow,
            version: 2);

        Assert.Multiple(() =>
        {
            Assert.That(campus.Id, Is.EqualTo("ICTU"));
            Assert.That(campus.Name, Is.EqualTo("Trường ĐH CNTT & TT"));
            Assert.That(campus.ShortName, Is.EqualTo("ICTU"));
            Assert.That(campus.Address, Is.EqualTo("Quyết Thắng, Thái Nguyên"));
            Assert.That(campus.IsCoordinatesVerified, Is.True);
            Assert.That(campus.IsDefault, Is.True);
            Assert.That(campus.Version, Is.EqualTo(2));
            Assert.That(campus.ConcurrencyToken, Is.EqualTo("2"));
            Assert.That(campus.UpdatedAtUtc, Is.EqualTo(FixedNow));
        });
    }

    [TestCase(double.NaN, 105.8)]
    [TestCase(90.0001, 105.8)]
    [TestCase(-90.0001, 105.8)]
    [TestCase(21.5, double.PositiveInfinity)]
    [TestCase(21.5, 180.0001)]
    [TestCase(21.5, -180.0001)]
    public void UpdateDetails_WithInvalidCoordinates_ThrowsDomainValidationExceptionAndLeavesStateUnchanged(
        double lat,
        double lng)
    {
        var campus = new Campus("ICTU", "ICTU Full", "ICTU", 21.5851, 105.8066, true, 1);

        Assert.Throws<DomainValidationException>(() =>
            campus.UpdateDetails("Updated", "UPD", "Address", lat, lng, true, FixedNow));

        Assert.Multiple(() =>
        {
            Assert.That(campus.Name, Is.EqualTo("ICTU Full"));
            Assert.That(campus.Latitude, Is.EqualTo(21.5851));
            Assert.That(campus.Longitude, Is.EqualTo(105.8066));
            Assert.That(campus.Version, Is.EqualTo(1));
        });
    }

    [Test]
    public void UpdateDetails_WithWhitespaceAddress_NormalizesToNullAndIncrementsVersion()
    {
        var campus = new Campus("TNUS", "TNUS Full", "TNUS", 21.5887, 105.80979, false, 2, address: "Old");

        campus.UpdateDetails(
            name: "  Đại học Khoa học  ",
            shortName: " TNUS ",
            address: "   ",
            latitude: 21.5890,
            longitude: 105.8100,
            isCoordinatesVerified: true,
            updatedAtUtc: FixedNow);

        Assert.Multiple(() =>
        {
            Assert.That(campus.Name, Is.EqualTo("Đại học Khoa học"));
            Assert.That(campus.ShortName, Is.EqualTo("TNUS"));
            Assert.That(campus.Address, Is.Null);
            Assert.That(campus.Latitude, Is.EqualTo(21.5890));
            Assert.That(campus.Longitude, Is.EqualTo(105.8100));
            Assert.That(campus.IsCoordinatesVerified, Is.True);
            Assert.That(campus.UpdatedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(campus.Version, Is.EqualTo(2));
            Assert.That(campus.ConcurrencyToken, Is.EqualTo("2"));
        });
    }

    // BR-ADM-06: Campus invariant guards for blank identifiers, names, and lengths.
    [TestCase("", "ICTU Full", "ICTU")]
    [TestCase("   ", "ICTU Full", "ICTU")]
    [TestCase("ICTU", "", "ICTU")]
    [TestCase("ICTU", "   ", "ICTU")]
    [TestCase("ICTU", "ICTU Full", "")]
    [TestCase("ICTU", "ICTU Full", "   ")]
    public void Constructor_WithBlankRequiredFields_ThrowsDomainValidationException(
        string id,
        string name,
        string shortName)
    {
        Assert.Throws<DomainValidationException>(() =>
            new Campus(id, name, shortName, 21.5851, 105.8066, isDefault: false, sortOrder: 1));
    }

    [Test]
    public void Constructor_WithNonPositiveVersion_ThrowsDomainValidationException()
    {
        Assert.Throws<DomainValidationException>(() =>
            new Campus("ICTU", "ICTU Full", "ICTU", 21.5851, 105.8066, isDefault: true, sortOrder: 1, version: 0));
    }

    // BR-ADM-06: UpdateDetails guards blank name/shortName and keeps existing state untouched.
    [TestCase("", "ICTU")]
    [TestCase("   ", "ICTU")]
    [TestCase("ICTU Updated", "")]
    [TestCase("ICTU Updated", "   ")]
    public void UpdateDetails_WithBlankNameOrShortName_ThrowsDomainValidationExceptionAndLeavesStateUnchanged(
        string name,
        string shortName)
    {
        var campus = new Campus("ICTU", "ICTU Full", "ICTU", 21.5851, 105.8066, isDefault: true, sortOrder: 1);

        Assert.Throws<DomainValidationException>(() =>
            campus.UpdateDetails(name, shortName, "Z115", 21.5852, 105.8067, isCoordinatesVerified: true, FixedNow));

        Assert.Multiple(() =>
        {
            Assert.That(campus.Name, Is.EqualTo("ICTU Full"));
            Assert.That(campus.ShortName, Is.EqualTo("ICTU"));
            Assert.That(campus.Version, Is.EqualTo(1));
        });
    }

    // BR-ADM-06: Exact boundary coordinates (-90/90, -180/180) are valid.
    [TestCase(-90.0, -180.0)]
    [TestCase(90.0, 180.0)]
    [TestCase(0.0, 0.0)]
    public void UpdateDetails_WithExactCoordinateBoundaries_Succeeds(double latitude, double longitude)
    {
        var campus = new Campus("ICTU", "ICTU Full", "ICTU", 21.5851, 105.8066, isDefault: true, sortOrder: 1);

        campus.UpdateDetails("ICTU Boundary", "ICTU", "Boundary Address", latitude, longitude, isCoordinatesVerified: true, FixedNow);

        Assert.Multiple(() =>
        {
            Assert.That(campus.Latitude, Is.EqualTo(latitude));
            Assert.That(campus.Longitude, Is.EqualTo(longitude));
            Assert.That(campus.Version, Is.EqualTo(2));
        });
    }

    [Test]
    public void UpdateDetails_WithOversizedFields_ThrowsDomainValidationException()
    {
        var campus = new Campus("ICTU", "ICTU Full", "ICTU", 21.5851, 105.8066, isDefault: true, sortOrder: 1);

        Assert.Multiple(() =>
        {
            Assert.Throws<DomainValidationException>(() =>
                campus.UpdateDetails(new string('a', Campus.MaxNameLength + 1), "ICTU", null, 21.5, 105.8, true, FixedNow));
            Assert.Throws<DomainValidationException>(() =>
                campus.UpdateDetails("ICTU", new string('s', Campus.MaxShortNameLength + 1), null, 21.5, 105.8, true, FixedNow));
            Assert.Throws<DomainValidationException>(() =>
                campus.UpdateDetails("ICTU", "ICTU", new string('d', Campus.MaxAddressLength + 1), 21.5, 105.8, true, FixedNow));
            Assert.That(campus.Version, Is.EqualTo(1));
        });
    }
}
