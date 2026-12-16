namespace RoomToRentRadar.Services.Navigation.Core;

/// <summary>
/// Canonical Shell route names (docs/ui-ux-spec.md §2.1). Pure C# so the role/tab logic
/// can be unit-tested without a MAUI host (T00.15).
/// </summary>
public static partial class AppRoutes
{
    // Bottom tabs (§2.1). "main" was renamed to "explore".
    public const string Explore = "explore";
    public const string Map = "map";
    public const string Saved = "saved";
    public const string MyListings = "my-listings";
    public const string Messages = "messages";
    public const string Moderation = "moderation";
    public const string Account = "account";

    // Auth flow.
    public const string Login = "login";
    public const string Register = "register";
    public const string VerifyEmail = "verify-email";
    public const string RoleSelection = "roleselection";
    public const string GoogleCompleteRegistration = "google-complete-registration";
    public const string TermsAndPrivacy = "auth/terms-privacy";

    // Detail routes (12). ROOM-03/ROOM-04/LL-03 are out of scope for T00.15.
    public const string RoomDetail = "room/detail";
    public const string RoomGallery = "room/gallery";
    public const string SearchFilters = "search/filters";
    public const string Compare = "compare";
    public const string ChatConversation = "chat/conversation";
    public const string SavedSearches = "saved-searches";
    public const string Notifications = "notifications";
    // Must not start with a tab route: MAUI reads "account/campus" as a path into the Account tab and throws.
    public const string AccountCampus = "account-campus";
    public const string AccountLanguage = "account/language";
    public const string ListingEditor = "listings/editor";
    public const string AdminReview = "admin/review";
    public const string AdminReport = "admin/report";

    // SCR-ROOM-04 (US12 / T12.2) — kept outside the 12 T00.15 placeholder DetailRoutes.
    public const string RoomReport = "report";

    // SCR-ROOM-04 user mode (US18 / T18.2, UC-19) — kept outside the 12 T00.15 placeholder DetailRoutes.
    public const string UserReport = "report-user";

    // SCR-ACC-04 My Reports history & status tracking (US18 / T18.3, UC-26) — kept outside the 12 T00.15 placeholder DetailRoutes.
    // Must not start with "account/" because MAUI treats it as a path into the Account tab.
    public const string MyReports = "my-reports";

    // SCR-LL-03 (US11 / T11.2) — House rules editor with versioning.
    public const string HouseRulesEditor = "house-rules-editor";

    // US19 / T19.2 — Admin user account detail (UC-45), kept outside the 12 T00.15 placeholder DetailRoutes.
    public const string AdminUser = "admin/user";

    // US21 / T21.2 — Admin Dashboard, Campus Master-Data Editor & Audit Logs Viewer (UC-44).
    public const string AdminDashboard = "admin/dashboard";
    public const string AdminCampuses = "admin/campuses";
    public const string AdminAuditLogs = "admin/audit-logs";

    public static readonly IReadOnlyList<string> DetailRoutes = new[]
    {
        RoomDetail,
        RoomGallery,
        SearchFilters,
        Compare,
        ChatConversation,
        SavedSearches,
        Notifications,
        AccountCampus,
        AccountLanguage,
        ListingEditor,
        AdminReview,
        AdminReport
    };
}