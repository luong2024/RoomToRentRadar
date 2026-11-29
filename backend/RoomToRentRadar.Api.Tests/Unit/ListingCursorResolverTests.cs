using RoomToRentRadar.Ports.Models.Listings;
using RoomToRentRadar.Shared.Listings;
using RoomToRentRadar.UseCases.Listings;

namespace RoomToRentRadar.Api.Tests.Unit;

[TestFixture]
public sealed class ListingCursorResolverTests
{
    private static readonly ListingFilters Filters = new(MinPrice: 1_000_000, Bedrooms: 2);
    private static readonly Guid ListingId = Guid.Parse("a6d4a502-8172-f03b-991b-121d1b1ecfba");
    private static readonly DateTime CreatedAt = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

    [Test]
    public void MissingCursor_ReturnsFirstPage()
    {
        var resolution = ListingCursorResolver.Resolve(CreateQuery(cursor: null));

        Assert.Multiple(() =>
        {
            Assert.That(resolution.IsSuccess, Is.True);
            Assert.That(resolution.Cursor, Is.Null);
            Assert.That(resolution.ErrorCode, Is.Null);
            Assert.That(resolution.ErrorDetail, Is.Null);
        });
    }

    [Test]
    public void MatchingCursor_IsResolved()
    {
        var encoded = ListingCursorCodec.Encode(
            ListingSort.Newest,
            ListingId,
            ListingFilterFingerprint.Compute(Filters),
            createdAt: CreatedAt);

        var resolution = ListingCursorResolver.Resolve(CreateQuery(encoded));

        Assert.Multiple(() =>
        {
            Assert.That(resolution.IsSuccess, Is.True);
            Assert.That(resolution.Cursor, Is.Not.Null);
            Assert.That(resolution.Cursor!.Id, Is.EqualTo(ListingId));
            Assert.That(resolution.Cursor.Sort, Is.EqualTo(ListingSort.Newest));
        });
    }

    [Test]
    public void MalformedCursor_IsRejected()
        => AssertRejected(
            CreateQuery("not-a-cursor"),
            ListingErrorCodes.InvalidCursor);

    [Test]
    public void CursorFromAnotherSort_IsRejected()
    {
        var encoded = ListingCursorCodec.Encode(
            ListingSort.PriceAsc,
            ListingId,
            ListingFilterFingerprint.Compute(Filters),
            price: 1_500_000);

        AssertRejected(CreateQuery(encoded), ListingErrorCodes.CursorSortMismatch);
    }

    [Test]
    public void CursorFromAnotherFilterSet_IsRejected()
    {
        var encoded = ListingCursorCodec.Encode(
            ListingSort.Newest,
            ListingId,
            ListingFilterFingerprint.Compute(Filters),
            createdAt: CreatedAt);

        var queryWithOtherFilters = CreateQuery(
            encoded,
            filters: new ListingFilters(MinPrice: 2_000_000, Bedrooms: 2));

        AssertRejected(queryWithOtherFilters, ListingErrorCodes.CursorFilterMismatch);
    }

    [Test]
    public void ExplicitFingerprint_IsCompared()
    {
        var encoded = ListingCursorCodec.Encode(
            ListingSort.Newest,
            ListingId,
            ListingFilterFingerprint.Compute(Filters),
            createdAt: CreatedAt);
        var query = CreateQuery(encoded);

        var matching = ListingCursorResolver.Resolve(
            query,
            ListingFilterFingerprint.Compute(Filters));
        var mismatching = ListingCursorResolver.Resolve(query, "another-fingerprint");

        Assert.Multiple(() =>
        {
            Assert.That(matching.IsSuccess, Is.True);
            Assert.That(mismatching.IsSuccess, Is.False);
            Assert.That(mismatching.ErrorCode, Is.EqualTo(ListingErrorCodes.CursorFilterMismatch));
        });
    }

    private static ListingQuery CreateQuery(
        string? cursor,
        ListingFilters? filters = null)
        => new(20, cursor, ListingSort.Newest, filters ?? Filters);

    private static void AssertRejected(ListingQuery query, string expectedCode)
    {
        var resolution = ListingCursorResolver.Resolve(query);

        Assert.Multiple(() =>
        {
            Assert.That(resolution.IsSuccess, Is.False);
            Assert.That(resolution.Cursor, Is.Null);
            Assert.That(resolution.ErrorCode, Is.EqualTo(expectedCode));
            Assert.That(resolution.ErrorDetail, Is.Not.Null.And.Not.Empty);
        });
    }
}