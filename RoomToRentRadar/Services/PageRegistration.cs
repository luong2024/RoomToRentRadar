using RoomToRentRadar.PageModels;
using RoomToRentRadar.Pages;

namespace RoomToRentRadar.Services;

/// <summary>
/// Explicit page + page-model DI registration (T00.15); no reflection scanning so registrations
/// stay visible and trim-safe.
/// </summary>
public static class PageRegistration
{
    public static IServiceCollection AddPage<TPage, TModel>(this IServiceCollection services)
        where TPage : class
        where TModel : class
    {
        services.AddTransient<TPage>();
        services.AddTransient<TModel>();
        return services;
    }

    public static IServiceCollection AddAppPages(this IServiceCollection services)
    {
        services.AddPage<MainLandingPage, MainLandingPageModel>();
        services.AddPage<AccountPlaceholderPage, AccountPageModel>();
        // The map keeps its drawn area and position while the user visits other tabs (US05).
        services.AddSingleton<MapPageModel>();
        services.AddTransient<MapPage>();
        // The room sheet over the map creates its own detail models. The container does not track them,
        // so each is freed once the sheet is closed.
        services.AddSingleton<Func<RoomDetailPageModel>>(
            provider => () => ActivatorUtilities.CreateInstance<RoomDetailPageModel>(provider));
        services.AddPage<SavedPlaceholderPage, SavedPageModel>();
        services.AddPage<MessagesPage, MessagesPageModel>();
        // My listings (Landlord tab, US08 / T08.6, SCR-LL-01)
        services.AddPage<MyListingsPage, MyListingsPageModel>();
        // Conversation (US14 / T14.2, SCR-CHAT-02)
        services.AddPage<ChatConversationPage, ChatConversationPageModel>();

        services.AddPage<LoginPage, LoginPageModel>();
        services.AddPage<CompleteGoogleRegistrationPage, CompleteGoogleRegistrationPageModel>();
        services.AddPage<RegisterPage, RegisterPageModel>();
        services.AddPage<VerifyEmailPage, VerifyEmailPageModel>();
        services.AddPage<RoleSelectionPage, RoleSelectionPageModel>();
        services.AddPage<TermsAndPrivacyPage, TermsAndPrivacyPageModel>();

        // One shared placeholder for the 12 detail routes and the moderation tab (T00.15).
        services.AddPage<PlaceholderPage, PlaceholderPageModel>();

        // Room Detail Screen (US02 / T02.2)
        services.AddPage<RoomDetailPage, RoomDetailPageModel>();

        // Photo Gallery & 360° Viewer (US03 / T03.2)
        services.AddPage<RoomGalleryPage, RoomGalleryPageModel>();

        // Report Listing Screen (US12 / T12.2, SCR-ROOM-04)
        services.AddPage<ReportListingPage, ReportListingPageModel>();

        // My Reports History Screen (US18 / T18.3, SCR-ACC-04)
        services.AddPage<MyReportsPage, MyReportsPageModel>();

        // Admin Report Resolution Screen (US12 / T12.3, SCR-ADM-03)
        services.AddPage<AdminReportDetailPage, AdminReportDetailPageModel>();

        // Admin Moderation Hub & User Account Detail (US19 / T19.2, SCR-ADM-01)
        services.AddPage<AdminModerationPage, AdminModerationPageModel>();
        services.AddPage<AdminUserDetailPage, AdminUserDetailPageModel>();

        // Admin Dashboard, Campus Editor & Audit Logs Viewer (US21 / T21.2)
        services.AddPage<AdminDashboardPage, AdminDashboardPageModel>();
        services.AddPage<AdminCampusEditorPage, AdminCampusEditorPageModel>();
        services.AddPage<AdminAuditLogsPage, AdminAuditLogsPageModel>();

        // Filters panel (US04 / T04.2)
        services.AddPage<FiltersPage, FiltersPageModel>();

        // Campus picker (US01 / T13.4)
        services.AddPage<CampusPickerPage, CampusPickerPageModel>();

        // Saved searches & alerts (US07 / T07.1)
        services.AddPage<SavedSearchesPage, SavedSearchesPageModel>();

        // Notifications inbox (US07 / T07.3, SCR-NOTI-01)
        services.AddPage<NotificationsPage, NotificationsPageModel>();

        // Room comparison screen (US10 / T10.1, SCR-CMP-01)
        services.AddPage<ComparePage, ComparePageModel>();

        // Listing editor wizard (US08 / T08.1, SCR-LL-02)
        services.AddPage<ListingEditorPage, ListingEditorPageModel>();

        // House rules editor with versioning (US11 / T11.2, SCR-LL-03)
        services.AddPage<HouseRulesEditorPage, HouseRulesEditorPageModel>();

        services.AddSingleton<UiCatalogPageModel>();
        services.AddTransient<UiCatalogPage>();

        return services;
    }
}