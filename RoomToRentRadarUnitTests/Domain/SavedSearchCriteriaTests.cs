using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadarUnitTests.Domain;

/// <summary>
/// US07 / T07.1 / BR-SRCH-01..07, BR-ALR-02: criteria invariants, bounding-box precomputation,
/// and exact room matching (status, rent, area, room types, campus distance, polygon).
/// </summary>
[TestFixture]
public class SavedSearchCriteriaTests
{
    private static readonly DateTime FixedNow = new(2026, 11, 20, 8, 0, 0, DateTimeKind.Utc);

    private static Campus CreateIctuCampus() => new(
        "ICTU",
        "Trường Đại học Công nghệ Thông tin và Truyền thông",
        "ICTU",
        21.5851,
        105.8066,
        isDefault: true,
        sortOrder: 1);

    private static GeoPolygon CreatePolygonAroundIctu() => new(
    [
        new GeoPoint(21.5800, 105.8000),
        new GeoPoint(21.5800, 105.8150),
        new GeoPoint(21.5920, 105.8150),
        new GeoPoint(21.5920, 105.8000)
    ]);

    private static Room CreateAvailableRoom(
        double lat = 21.5860,
        double lng = 105.8070,
        long rent = 1_800_000,
        double area = 20.0,
        RoomType type = RoomType.BoardingRoom,
        bool approved = true)
    {
        if (!approved)
        {
            return Room.Reconstitute(
                id: Guid.NewGuid().ToString("N"),
                landlordId: "landlord-1",
                title: "Phòng trọ gần ICTU",
                roomType: type,
                monthlyRentVnd: rent,
                depositVnd: rent,
                areaM2: area,
                addressLine: "Ngõ 1 Z115",
                ward: "Tân Thịnh",
                district: "TP. Thái Nguyên",
                latitude: lat,
                longitude: lng,
                status: ListingStatus.PendingReview,
                createdAtUtc: FixedNow,
                lastUpdatedAtUtc: FixedNow,
                version: 1);
        }

        return Room.Create(
            landlordId: "landlord-1",
            title: "Phòng trọ gần ICTU",
            roomType: type,
            monthlyRentVnd: rent,
            depositVnd: rent,
            areaM2: area,
            addressLine: "Ngõ 1 Z115",
            ward: "Tân Thịnh",
            district: "TP. Thái Nguyên",
            latitude: lat,
            longitude: lng,
            description: null,
            utcNow: FixedNow);
    }

    [TestCase(-1, null, "INVALID_PRICE_RANGE")]
    [TestCase(null, -100, "INVALID_PRICE_RANGE")]
    [TestCase(3_000_000, 2_000_000, "INVALID_PRICE_RANGE")]
    public void Ctor_InvalidRentRange_ThrowsDomainValidationException(long? minRent, long? maxRent, string expectedCode)
    {
        var ex = Assert.Throws<DomainValidationException>(() =>
            new SavedSearchCriteria("ICTU", minRent, maxRent, null, null, null, null, "distance", null));

        Assert.That(ex!.ErrorCode, Is.EqualTo(expectedCode));
    }

    [TestCase(-1.0, null, "INVALID_AREA_RANGE")]
    [TestCase(double.NaN, null, "INVALID_AREA_RANGE")]
    [TestCase(30.0, 20.0, "INVALID_AREA_RANGE")]
    public void Ctor_InvalidAreaRange_ThrowsDomainValidationException(double? minArea, double? maxArea, string expectedCode)
    {
        var ex = Assert.Throws<DomainValidationException>(() =>
            new SavedSearchCriteria("ICTU", null, null, minArea, maxArea, null, null, "distance", null));

        Assert.That(ex!.ErrorCode, Is.EqualTo(expectedCode));
    }

    [TestCase(0.05)]
    [TestCase(50.1)]
    [TestCase(double.PositiveInfinity)]
    public void Ctor_InvalidDistance_ThrowsDomainValidationException(double distanceKm)
    {
        var ex = Assert.Throws<DomainValidationException>(() =>
            new SavedSearchCriteria("ICTU", null, null, null, null, null, distanceKm, "distance", null));

        Assert.That(ex!.ErrorCode, Is.EqualTo("INVALID_DISTANCE_RANGE"));
    }

    [Test]
    public void Ctor_UnknownSortOrNewestWithPolygon_ThrowsInvalidSortOption()
    {
        var unknownSort = Assert.Throws<DomainValidationException>(() =>
            new SavedSearchCriteria("ICTU", null, null, null, null, null, null, "rating_desc", null));
        var newestWithPolygon = Assert.Throws<DomainValidationException>(() =>
            new SavedSearchCriteria("ICTU", null, null, null, null, null, null, "newest", CreatePolygonAroundIctu()));

        Assert.Multiple(() =>
        {
            Assert.That(unknownSort!.ErrorCode, Is.EqualTo("INVALID_SORT_OPTION"));
            Assert.That(newestWithPolygon!.ErrorCode, Is.EqualTo("INVALID_SORT_OPTION"));
        });
    }

    [Test]
    public void Ctor_InvalidRoomTypeEnum_ThrowsValidationFailed()
    {
        var ex = Assert.Throws<DomainValidationException>(() =>
            new SavedSearchCriteria("ICTU", null, null, null, null, new[] { (RoomType)999 }, null, "distance", null));

        Assert.That(ex!.ErrorCode, Is.EqualTo("VALIDATION_FAILED"));
    }

    [Test]
    public void Ctor_WithPolygon_PrecomputesBoundingBox()
    {
        var polygon = CreatePolygonAroundIctu();
        var criteria = new SavedSearchCriteria("ICTU", 1_000_000, 3_000_000, 15, 30,
            new[] { RoomType.BoardingRoom, RoomType.BoardingRoom }, 2.0, "price_asc", polygon);

        Assert.Multiple(() =>
        {
            Assert.That(criteria.BboxMinLat, Is.EqualTo(polygon.MinLatitude));
            Assert.That(criteria.BboxMaxLat, Is.EqualTo(polygon.MaxLatitude));
            Assert.That(criteria.BboxMinLng, Is.EqualTo(polygon.MinLongitude));
            Assert.That(criteria.BboxMaxLng, Is.EqualTo(polygon.MaxLongitude));
            Assert.That(criteria.RoomTypes, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public void Matches_AvailableRoomWithinAllFiltersAndPolygon_ReturnsTrue()
    {
        var campus = CreateIctuCampus();
        var criteria = new SavedSearchCriteria(
            "ICTU",
            minRentVnd: 1_500_000,
            maxRentVnd: 2_500_000,
            minAreaM2: 15,
            maxAreaM2: 25,
            roomTypes: new[] { RoomType.BoardingRoom },
            maxDistanceKm: 1.5,
            sortBy: "distance",
            polygon: CreatePolygonAroundIctu());

        var room = CreateAvailableRoom();

        Assert.That(criteria.Matches(room, campus), Is.True);
    }

    [Test]
    public void Matches_PendingOrRentedOrUnpublishedRoom_ReturnsFalse()
    {
        var campus = CreateIctuCampus();
        var criteria = new SavedSearchCriteria("ICTU", null, null, null, null, null, null, "distance", null);

        var pending = CreateAvailableRoom(approved: false);
        var rented = CreateAvailableRoom();
        rented.MarkRented();
        var unpublished = CreateAvailableRoom();
        unpublished.Unpublish();

        Assert.Multiple(() =>
        {
            Assert.That(criteria.Matches(pending, campus), Is.False);
            Assert.That(criteria.Matches(rented, campus), Is.False);
            Assert.That(criteria.Matches(unpublished, campus), Is.False);
        });
    }

    [Test]
    public void Matches_RoomOutsideRentAreaTypeDistanceOrPolygon_ReturnsFalse()
    {
        var campus = CreateIctuCampus();
        var criteria = new SavedSearchCriteria(
            "ICTU",
            minRentVnd: 1_500_000,
            maxRentVnd: 2_000_000,
            minAreaM2: 18,
            maxAreaM2: 25,
            roomTypes: new[] { RoomType.BoardingRoom },
            maxDistanceKm: 1.0,
            sortBy: "distance",
            polygon: CreatePolygonAroundIctu());

        Assert.Multiple(() =>
        {
            Assert.That(criteria.Matches(CreateAvailableRoom(rent: 2_500_000), campus), Is.False);
            Assert.That(criteria.Matches(CreateAvailableRoom(area: 12), campus), Is.False);
            Assert.That(criteria.Matches(CreateAvailableRoom(type: RoomType.MiniApartment), campus), Is.False);
            Assert.That(criteria.Matches(CreateAvailableRoom(lat: 21.5600, lng: 105.8066), campus), Is.False);
            // Inside 1km of ICTU? 21.5950 is outside polygon maxLat 21.5920
            Assert.That(criteria.Matches(CreateAvailableRoom(lat: 21.5930, lng: 105.8066), campus), Is.False);
        });
    }
}
