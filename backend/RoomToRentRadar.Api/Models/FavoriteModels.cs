namespace RoomToRentRadar.Api.Models
{
    // ============================================================================
    // US07 / T07.1 — "M" of the MVC Web API: response models for FavoritesController.
    // No request body: the user comes from the JWT and the room id from the route (PUT/DELETE /api/favorites/{roomId}).
    // Errors reuse ErrorResponse (AuthModels.cs).
    // ============================================================================

    /// <summary>
    /// One room in GET /api/favorites, read live from the room table.
    /// AC3: <see cref="MonthlyRent"/> is the current rent, <see cref="Status"/> / <see cref="IsAvailable"/> the latest
    /// availability (a favorite that is no longer available stays in the list so the student can see it changed).
    /// Landlord contact is not included; the app opens the detail screen (US03) for that.
    /// </summary>
    public sealed record FavoriteRoomResponse(
        int Id,
        string Title,
        decimal MonthlyRent,
        double Area,
        string RoomType,
        string Address,
        string Ward,
        double DistanceToCampusKm,
        string ThumbnailUrl,
        bool IsVerified,
        string Status,
        bool IsAvailable,
        string UpdatedAt);

    /// <summary>
    /// Result of PUT / DELETE /api/favorites/{roomId}: the room's favorite state after the call.
    /// Both calls are idempotent (AC4), so the app can resend them or use PUT to undo a removal.
    /// </summary>
    public sealed record FavoriteStateResponse(int RoomId, bool IsFavorite);
}
