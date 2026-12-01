using RoomToRentRadar.Api.Helpers;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;

namespace RoomToRentRadarUnitTests.Api;

[TestFixture]
public class PagingHelperTests
{
    [Test]
    public void Normalize_WithNullInputs_UsesOpenApiDefaults()
    {
        var page = PagingHelper.Normalize();

        Assert.That(page.PageNumber, Is.EqualTo(1));
        Assert.That(page.PageSize, Is.EqualTo(20));
    }

    [Test]
    public void Normalize_WithOutOfRangeInputs_ClampsToAllowedBounds()
    {
        var page = PagingHelper.Normalize(pageNumber: 0, pageSize: 100);

        Assert.That(page.PageNumber, Is.EqualTo(1));
        Assert.That(page.PageSize, Is.EqualTo(50));
    }

    [Test]
    public void ValidateOrThrow_WithNullInputs_UsesDefaults()
    {
        var page = PagingHelper.ValidateOrThrow();

        Assert.That(page.PageNumber, Is.EqualTo(1));
        Assert.That(page.PageSize, Is.EqualTo(20));
    }

    [Test]
    public void ValidateOrThrow_WhenInvalidPageNumber_ThrowsDomainValidationException()
    {
        var ex = Assert.Throws<DomainValidationException>(() => PagingHelper.ValidateOrThrow(pageNumber: 0, pageSize: 10));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
    }

    [Test]
    public void ValidateOrThrow_WhenPageSizeExceedsMax_ThrowsDomainValidationException()
    {
        var ex = Assert.Throws<DomainValidationException>(() => PagingHelper.ValidateOrThrow(pageNumber: 1, pageSize: 51));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
    }

    [Test]
    public void ToPagedResult_ReturnsExpectedPagedResult()
    {
        var page = PagingHelper.ValidateOrThrow(pageNumber: 1, pageSize: 2);
        var result = PagingHelper.ToPagedResult(new[] { 10, 20 }, totalCount: 5, page);

        Assert.That(result.Items, Is.EqualTo(new[] { 10, 20 }));
        Assert.That(result.TotalCount, Is.EqualTo(5));
        Assert.That(result.TotalPages, Is.EqualTo(3));
        Assert.That(result.HasNextPage, Is.True);
        Assert.That(result.HasPreviousPage, Is.False);
    }
}
