namespace RoomToRentRadar.Application.UseCases.RoomListings;

internal static class RoomListingCachePolicy
{
    internal static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(2);
}
