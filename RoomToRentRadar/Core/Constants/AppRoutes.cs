namespace RoomToRentRadar.Core.Constants;

/// <summary>
/// Centralized route names for Shell navigation.
/// </summary>
public static class AppRoutes
{
    public const string Home = "home";
    public const string RoomDetail = "room-detail";
    public const string PhotoViewer = "room-photo-viewer";
    public const string PanoramaViewer = "room-360-viewer";
    public const string ManageRoomMedia = "manage-room-media";
    public const string RoomComparison = "room-comparison";
    public const string RoomListings = "rooms";
    public const string RoomListingsTabQueryKey = "bottomTab";
    public const string ExploreTab = "explore";
    public const string FavoritesTab = "favorites";
    public const string Explore = $"//{RoomListings}?{RoomListingsTabQueryKey}={ExploreTab}";
    public const string MapSearch = "map";
    public const string CreateListing = "rooms/create";
    public const string MyListings = "rooms/my";
    public const string EditListing = "edit-listing";
    public const string ListingLocationPicker = "listing-location-picker";
    public const string RoomDetails = "rooms/details";
    public const string Booking = "booking";
    public const string RoommateMatching = "roommates";
    public const string Profile = "profile";
    public const string Login = "auth/login";
    public const string AdminModeration = "admin/moderation";
    public const string AdminModerationShell = "admin-moderation";
}
