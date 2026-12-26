namespace RoomToRentRadar.Core.Constants;

/// <summary>
/// Centralized route names for Shell navigation.
/// </summary>
public static class AppRoutes
{
    public const string Home = "home";
    public const string RoomDetail = "room-detail";
    public const string InspectionChecklist = "inspection-checklist";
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
    // Use a single-segment route so MAUI Shell does not reject it as relative routing to the "rooms" ShellContent element.
    public const string CreateListing = "post-listing";
    public const string MyListings = "rooms/my";
    public const string EditListing = "edit-listing";
    public const string ListingLocationPicker = "listing-location-picker";
    public const string RoomDetails = "rooms/details";
    public const string RentalInbox = "rental-inbox";
    public const string RentalReviewDetail = "rental-review-detail";
    public const string RentalConfirmationForm = "rental-confirmation-form";
    public const string RentalConfirmationHistory = "rental-confirmation-history";
    public const string RentalConfirmationDetail = "rental-confirmation-detail";
    public const string DepositCheckout = "deposit-checkout";
    public const string DepositPaymentResult = "deposit-payment-result";
    public const string DepositHistory = "deposit-history";
    public const string DepositNotifications = "deposit-notifications";
    public const string Booking = "booking";
    public const string ViewingAppointments = "viewings";
    public const string Conversations = "conversations";
    public const string Conversation = "conversation";
    public const string RoommateMatching = "roommates";
    public const string Profile = "profile";
    public const string AlertSettings = "alert-settings";
    public const string Login = "auth/login";
    public const string AdminModeration = "admin/moderation";
    public const string AdminModerationShell = "admin-moderation";
}
