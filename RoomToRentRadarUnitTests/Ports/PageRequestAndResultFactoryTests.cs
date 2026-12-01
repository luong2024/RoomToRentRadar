using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;

namespace RoomToRentRadarUnitTests.Ports;

[TestFixture]
public class PageRequestAndResultFactoryTests
{
    [Test]
    public void Normalize_WithDefaults_ReturnsPage1Size20AndZeroSkip()
    {
        var page = PageRequest.Normalize();

        Assert.That(page.PageNumber, Is.EqualTo(1));
        Assert.That(page.PageSize, Is.EqualTo(20));
        Assert.That(page.Skip, Is.EqualTo(0));
        Assert.That(page.Take, Is.EqualTo(20));
    }

    [Test]
    public void Normalize_WhenOutOfBounds_ClampsToValidRange()
    {
        var page = PageRequest.Normalize(pageNumber: -3, pageSize: 999);

        Assert.That(page.PageNumber, Is.EqualTo(1));
        Assert.That(page.PageSize, Is.EqualTo(PageRequest.MaxPageSize));
    }

    [Test]
    public void Normalize_WhenPageSizeBelowOne_ClampsToOne()
    {
        var page = PageRequest.Normalize(pageNumber: 3, pageSize: 0);

        Assert.That(page.PageNumber, Is.EqualTo(3));
        Assert.That(page.PageSize, Is.EqualTo(1));
        Assert.That(page.Skip, Is.EqualTo(2));
        Assert.That(page.Take, Is.EqualTo(1));
    }

    [Test]
    public void Normalize_WhenMaxPageSizeBelowOne_ThrowsArgumentOutOfRangeException()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PageRequest.Normalize(1, 10, maxPageSize: 0));
    }

    [Test]
    public void Validate_WithValidBounds_ReturnsPageRequestWithCorrectSkip()
    {
        var page = PageRequest.Validate(pageNumber: 4, pageSize: 15);

        Assert.That(page.PageNumber, Is.EqualTo(4));
        Assert.That(page.PageSize, Is.EqualTo(15));
        Assert.That(page.Skip, Is.EqualTo(45));
        Assert.That(page.Take, Is.EqualTo(15));
    }

    [TestCase(0)]
    [TestCase(-1)]
    public void Validate_WhenPageNumberLessThanOne_ThrowsDomainValidationException(int pageNumber)
    {
        var ex = Assert.Throws<DomainValidationException>(() => PageRequest.Validate(pageNumber, 20));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
    }

    [TestCase(0)]
    [TestCase(-5)]
    [TestCase(51)]
    public void Validate_WhenPageSizeOutOfRange_ThrowsDomainValidationException(int pageSize)
    {
        var ex = Assert.Throws<DomainValidationException>(() => PageRequest.Validate(1, pageSize));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
    }

    [Test]
    public void PagedResultFactory_Create_PopulatesItemsAndPaginationMetadata()
    {
        var page = PageRequest.Validate(2, 10);
        var items = new[] { "a", "b" };

        var result = PagedResultFactory.Create(items, totalCount: 25, page);

        Assert.That(result.Items, Is.EqualTo(items));
        Assert.That(result.TotalCount, Is.EqualTo(25));
        Assert.That(result.PageNumber, Is.EqualTo(2));
        Assert.That(result.PageSize, Is.EqualTo(10));
        Assert.That(result.TotalPages, Is.EqualTo(3));
        Assert.That(result.HasPreviousPage, Is.True);
        Assert.That(result.HasNextPage, Is.True);
    }

    [Test]
    public void PagedResultFactory_Empty_ReturnsZeroItemsAndZeroTotalCount()
    {
        var page = PageRequest.Normalize(1, 20);

        var result = PagedResultFactory.Empty<string>(page);

        Assert.That(result.Items, Is.Empty);
        Assert.That(result.TotalCount, Is.Zero);
        Assert.That(result.TotalPages, Is.Zero);
        Assert.That(result.HasPreviousPage, Is.False);
        Assert.That(result.HasNextPage, Is.False);
    }

    [Test]
    public void PagedResultFactory_Create_WhenNegativeTotalCount_ThrowsArgumentOutOfRangeException()
    {
        var page = PageRequest.Normalize();

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            PagedResultFactory.Create(Array.Empty<string>(), totalCount: -1, page));
    }

    [Test]
    public void Skip_WhenPageNumberIsIntMaxValue_DoesNotOverflow()
    {
        var page = PageRequest.Validate(pageNumber: int.MaxValue, pageSize: PageRequest.MaxPageSize);

        var expectedSkip = ((long)int.MaxValue - 1) * PageRequest.MaxPageSize;
        Assert.That(page.Skip, Is.EqualTo(expectedSkip));
        Assert.That(page.Skip, Is.GreaterThan(0L));
    }

    [Test]
    public void PagedResultFactory_Create_WhenItemsIsNull_ThrowsArgumentNullException()
    {
        var page = PageRequest.Normalize();

        Assert.Throws<ArgumentNullException>(() =>
            PagedResultFactory.Create<string>(null!, totalCount: 0, page));
    }

    [Test]
    public void PagedResultFactory_Create_WhenPageIsNull_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() =>
            PagedResultFactory.Create(Array.Empty<string>(), totalCount: 0, page: null!));
    }

    [Test]
    public void PagedResultFactory_Empty_WhenPageIsNull_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() =>
            PagedResultFactory.Empty<string>(null!));
    }
}
