namespace RoomToRentRadar.Ports.Models.Listings;

public static class ListingErrorCodes
{
    public const string NotFound = "listing_not_found";
    public const string InvalidCursor = "invalid_cursor";
    public const string CursorSortMismatch = "cursor_sort_mismatch";
    public const string CursorFilterMismatch = "cursor_filter_mismatch";
}