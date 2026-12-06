namespace RoomToRentRadar.Application.DTOs;

/// <summary>
/// Canonical data transfer object representing a room listing returned by GET /api/v1/rooms.
/// </summary>
public sealed record RoomListingDto(
    string Id,
    string Title,
    decimal MonthlyRent,
    string Currency,
    double AreaSquareMeters,
    double? DistanceToCampusKm,
    bool IsVerified,
    string Address,
    string? ThumbnailUrl,
    string CampusId,
    string RoomType = "",
    IReadOnlyList<string>? Amenities = null,
    DateTimeOffset? CreatedAt = null);
