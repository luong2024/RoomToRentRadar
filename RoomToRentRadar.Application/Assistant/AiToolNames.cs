namespace RoomToRentRadar.Application.Assistant;

public static class AiToolNames
{
    public const string SearchRooms = "search_rooms";
    public const string GetRoomDetail = "get_room_detail";
    public const string CompareRooms = "compare_rooms";
    public const string PrefillSearchFilters = "prefill_search_filters";
    public const string NavigateStudentScreen = "navigate_student_screen";

    public const string ListMyListings = "list_my_listings";
    public const string GetMyListing = "get_my_listing";
    public const string NavigateMyListings = "navigate_my_listings";
    public const string DraftListingInfo = "draft_listing_info";
    public const string DraftHouseRules = "draft_house_rules";
    public const string ChangeListingStatus = "change_listing_status";

    public const string GetAdminDashboardSummary = "get_admin_dashboard_summary";
    public const string ListPendingLandlords = "list_pending_landlords";
    public const string ListOpenReports = "list_open_reports";
    public const string NavigateAdminScreen = "navigate_admin_screen";
}

public static class AiClientActionTypes
{
    public const string Navigate = "Navigate";
    public const string PrefillSearchFilters = "PrefillSearchFilters";
    public const string OpenListingDraft = "OpenListingDraft";
    public const string OpenHouseRulesDraft = "OpenHouseRulesDraft";
    public const string RequireSignIn = "RequireSignIn";
}
