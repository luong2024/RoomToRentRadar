using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.UseCases;

namespace RoomToRentRadar.Application.Tests;

public class SearchQueryNormalizerTests
{
    private readonly SearchQueryNormalizer _normalizer = new();

    [Test]
    public void Normalize_DefaultAndWhitespacePreservePaginationAndOptionalFilters()
    {
        var defaults = _normalizer.Normalize(null);
        var result = _normalizer.Normalize(new SearchRoomsQuery { CampusId = " campus ", Keyword = "  " });
        Assert.Multiple(() =>
        {
            Assert.That(defaults.PageNumber, Is.EqualTo(1));
            Assert.That(defaults.PageSize, Is.EqualTo(20));
            Assert.That(result.CampusId, Is.EqualTo("campus"));
            Assert.That(result.Keyword, Is.Null);
            Assert.That(result.RadiusInKm, Is.Null);
        });
    }

    [TestCase(" price ", " DESC ", "price_desc")]
    [TestCase("area", "asc", "area_asc")]
    [TestCase("distance", null, "distance_asc")]
    [TestCase("PriceAsc", "desc", "price_asc")]
    [TestCase("DistanceDesc", null, "distance_desc")]
    [TestCase("Newest", "asc", "newest")]
    public void Normalize_PreservesSortAliases(string sort, string? order, string expected)
    {
        var result = _normalizer.Normalize(new SearchRoomsQuery { SortBy = sort, SortOrder = order });
        Assert.That(result.SortBy, Is.EqualTo(expected));
        Assert.That(result.SortOrder, Is.Null);
    }

    [TestCase("unknown", null)]
    [TestCase(null, "invalid")]
    public void Normalize_RejectsInvalidSort(string? sort, string? order)
    {
        Assert.Throws<ArgumentException>(() => _normalizer.Normalize(new SearchRoomsQuery { SortBy = sort, SortOrder = order }));
    }

    [TestCase(null, 0)]
    [TestCase(0, null)]
    [TestCase(91, 0)]
    [TestCase(0, -181)]
    [TestCase(double.NaN, 0)]
    [TestCase(0, double.PositiveInfinity)]
    public void Normalize_RejectsIncompleteOrInvalidCoordinates(double? latitude, double? longitude)
    {
        Assert.Throws<ArgumentException>(() => _normalizer.Normalize(new SearchRoomsQuery { Latitude = latitude, Longitude = longitude }));
    }

    [TestCase(1, 1)]
    [TestCase(100000, 100)]
    public void ValidateResolvedQuery_AcceptsPaginationBoundaries(int page, int size)
    {
        Assert.DoesNotThrow(() => _normalizer.ValidateResolvedQuery(new SearchRoomsQuery { PageNumber = page, PageSize = size }));
    }

    [TestCase(0, 20)]
    [TestCase(100001, 20)]
    [TestCase(1, 0)]
    [TestCase(1, 101)]
    public void ValidateResolvedQuery_RejectsOutOfRangePagination(int page, int size)
    {
        Assert.Throws<ArgumentException>(() => _normalizer.ValidateResolvedQuery(new SearchRoomsQuery { PageNumber = page, PageSize = size }));
    }

    [Test]
    public void LegacyPageSize_PreservesItsOwnCapAndError()
    {
        Assert.DoesNotThrow(() => SearchQueryNormalizer.ValidateLegacyPageSize(50));
        var error = Assert.Throws<ArgumentException>(() => SearchQueryNormalizer.ValidateLegacyPageSize(51));
        Assert.That(error!.Message, Is.EqualTo("PageSize không được vượt quá 50."));
        Assert.DoesNotThrow(() => _normalizer.ValidateResolvedQuery(new SearchRoomsQuery { PageSize = 100 }));
    }

    [TestCase("price")]
    [TestCase("area")]
    [TestCase("radius")]
    [TestCase("distance")]
    public void ValidateResolvedQuery_RejectsInvalidRangesOrMissingOrigin(string condition)
    {
        var query = condition switch
        {
            "price" => new SearchRoomsQuery { MinPrice = 2, MaxPrice = 1 },
            "area" => new SearchRoomsQuery { MinArea = 2, MaxArea = 1 },
            "radius" => new SearchRoomsQuery { RadiusInKm = 1 },
            _ => new SearchRoomsQuery { SortBy = "distance_desc" }
        };
        Assert.Throws<ArgumentException>(() => _normalizer.ValidateResolvedQuery(query));
    }
}
