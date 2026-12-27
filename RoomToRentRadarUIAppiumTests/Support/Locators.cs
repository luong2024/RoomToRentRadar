namespace RoomToRentRadarUIAppiumTests.Support;

public static class Locators
{
    public const string TabExplore = "Tab_explore";
    public const string TabMap = "Tab_map";
    public const string TabSaved = "Tab_saved";
    public const string TabMessages = "Tab_messages";
    public const string TabAccount = "Tab_account";

    public const string AccountGuestCard = "AccountGuestCard";
    public const string AccountSignInButton = "AccountSignInButton";
    public const string AccountRegisterButton = "AccountRegisterButton";
    public const string AccountUserEmail = "AccountUserEmail";
    public const string AccountLanguageRow = "AccountLanguageRow";
    public const string AccountSignOutButton = "AccountSignOutButton";

    public const string LoginEmailInput = "LoginEmailInput";
    public const string LoginPasswordInput = "LoginPasswordInput";
    public const string LoginSignInButton = "LoginSignInButton";
    public const string LoginErrorBanner = "LoginErrorBanner";
    public const string LoginSignUpButton = "LoginSignUpButton";
    public const string LoginContinueAsGuestButton = "LoginContinueAsGuestButton";

    public const string RoleStudentCard = "RoleStudentCard";
    public const string RoleLandlordCard = "RoleLandlordCard";
    public const string RoleContinueButton = "RoleContinueButton";

    public const string RegisterFullNameInput = "RegisterFullNameInput";
    public const string RegisterEmailInput = "RegisterEmailInput";
    public const string RegisterStudentCodeInput = "RegisterStudentCodeInput";
    public const string RegisterPasswordInput = "RegisterPasswordInput";
    public const string RegisterConfirmPasswordInput = "RegisterConfirmPasswordInput";
    public const string RegisterTermsCheckBox = "RegisterTermsCheckBox";
    public const string RegisterTermsLink = "RegisterTermsLink";
    public const string RegisterTermsError = "RegisterTermsError";
    public const string RegisterSubmitButton = "RegisterSubmitButton";

    public const string TermsAcceptButton = "TermsAcceptButton";

    public const string ExploreCampusChip = "ExploreCampusChip";
    public const string ExploreCampusName = "ExploreCampusName";

    public const string CampusSearchInput = "CampusSearchInput";
    public const string CampusOptionRow = "CampusOptionRow";
    public const string CampusUseButton = "CampusUseButton";
    public const string ExploreResultCount = "ExploreResultCount";
    public const string ExploreRoomsList = "ExploreRoomsList";
    public const string ExploreFiltersButton = "ExploreFiltersButton";
    public const string ExploreFiltersBadgeCount = "ExploreFiltersBadgeCount";
    public const string ExploreSortButton = "ExploreSortButton";
    public const string ExploreMapButton = "ExploreMapButton";
    public const string ActiveFilterChipsContainer = "ActiveFilterChipsContainer";
    public const string ActiveFilterChip = "ActiveFilterChip";
    public const string ExploreClearFiltersButton = "ExploreClearFiltersButton";

    public const string RoomCard = "RoomCard";
    public const string RoomCardPrice = "RoomCardPrice";
    public const string RoomCardTitle = "RoomCardTitle";
    public const string RoomCardDistance = "RoomCardDistance";

    public const string FiltersMaxDistance1Km = "FiltersMaxDistance1Km";
    public const string FiltersClearButton = "FiltersClearButton";
    public const string FiltersCloseButton = "FiltersCloseButton";
    public const string FiltersApplyButton = "FiltersApplyButton";

    public const string RoomDetailContent = "RoomDetailContent";
    public const string RoomDetailTitle = "RoomDetailTitle";
    public const string RoomDetailPrice = "RoomDetailPrice";
    public const string RoomDetailBackButton = "RoomDetailBackButton";
    public const string RoomDetailReportListingButton = "RoomDetailReportListingButton";

    public const string ReportPageTitle = "ReportPageTitle";
    public const string ReportCloseButton = "ReportCloseButton";
    public const string ReportReasonRow = "ReportReasonRow";
    public const string ReportNoteEditor = "ReportNoteEditor";
    public const string ReportNoteErrorLabel = "ReportNoteErrorLabel";
    public const string ReportSubmitErrorBanner = "ReportSubmitErrorBanner";
    public const string ReportSubmitErrorMessage = "ReportSubmitErrorMessage";
    public const string ReportSubmitButton = "ReportSubmitButton";
    public const string ReportConfirmationTitle = "ReportConfirmationTitle";
    public const string ReportConfirmationDoneButton = "ReportConfirmationDoneButton";
    public const string ReportConfirmationViewMyReportsButton = "ReportConfirmationViewMyReportsButton";
    public const string ReportGuestPrompt = "ReportGuestPrompt";
    public const string ReportGuestSignInButton = "ReportGuestSignInButton";
    public const string ReportGuestNotNowButton = "ReportGuestNotNowButton";

    public const string Map = "ExploreMap";
    public const string MapAttribution = "MapAttributionPill";
    public const string MapPreviewCard = "MapPreviewCard";
    public const string RoomDetailPreviewMap = "RoomDetailPreviewMap";

    public static string ResourceId(string packageName, string automationId) =>
        $"{packageName}:id/{automationId}";
}
