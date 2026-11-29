using RoomToRentRadar.Ports.Models.Listings;

namespace RoomToRentRadar.UseCases.Listings;

/// <summary>
/// Resolves the optional paging cursor of a listing search. A cursor is opaque to
/// callers but bound to a sort and to a filter fingerprint, so a request that changes
/// either is rejected instead of silently skipping rows.
/// </summary>
public static class ListingCursorResolver
{
    private const string InvalidCursorDetail = "cursor is not a valid listings cursor.";
    private const string SortMismatchDetail = "cursor does not belong to the requested sort.";
    private const string FilterMismatchDetail = "cursor does not belong to the requested filters.";

    public static ListingCursorResolution Resolve(ListingQuery query)
        => Resolve(query, ListingFilterFingerprint.Compute(query.Filters));

    public static ListingCursorResolution Resolve(ListingQuery query, string filterFingerprint)
    {
        if (query.Cursor is null)
        {
            return ListingCursorResolution.FirstPage();
        }

        if (!ListingCursorCodec.TryDecode(query.Cursor, out var cursor))
        {
            return ListingCursorResolution.Failure(
                ListingErrorCodes.InvalidCursor,
                InvalidCursorDetail);
        }

        if (cursor.Sort != query.Sort)
        {
            return ListingCursorResolution.Failure(
                ListingErrorCodes.CursorSortMismatch,
                SortMismatchDetail);
        }

        if (!string.Equals(cursor.FilterFingerprint, filterFingerprint, StringComparison.Ordinal))
        {
            return ListingCursorResolution.Failure(
                ListingErrorCodes.CursorFilterMismatch,
                FilterMismatchDetail);
        }

        return ListingCursorResolution.Success(cursor);
    }
}