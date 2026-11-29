using RoomToRentRadar.Ports.Models.Listings;

namespace RoomToRentRadar.UseCases.Listings;

/// <summary>
/// The outcome of resolving an optional paging cursor: either the decoded cursor (or
/// <c>null</c> for the first page) or a stable error code for the boundary to map.
/// </summary>
public sealed record ListingCursorResolution(
    ListingCursor? Cursor,
    string? ErrorCode,
    string? ErrorDetail)
{
    public bool IsSuccess => ErrorCode is null;

    public static ListingCursorResolution FirstPage() => new(null, null, null);

    public static ListingCursorResolution Success(ListingCursor cursor) => new(cursor, null, null);

    public static ListingCursorResolution Failure(string code, string detail) => new(null, code, detail);
}