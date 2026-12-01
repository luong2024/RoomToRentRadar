using RoomToRentRadar.Models;

namespace RoomToRentRadar.Api.Models
{
    // ============================================================================
    // US05 / T05.1 — "M" of the MVC Web API: response model for RoomSearchController.
    // Reuses RoomCardResponse (RoomListingModels.cs) and ErrorResponse (AuthModels.cs).
    // ============================================================================

    /// <summary>
    /// Search result payload for GET /api/rooms/search (US05 AC1-AC4).
    /// Includes <see cref="TotalCount"/> and <see cref="ActiveFilterCount"/> so the client
    /// can always display result counts and active filter badges (AC3).
    /// </summary>
    public sealed record RoomSearchResponse(
        int TotalCount,
        int ActiveFilterCount,
        string SortBy,
        RoomFilterCriteria AppliedFilters,
        IReadOnlyList<RoomCardResponse> Items);
}
