using System.Diagnostics;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Fonts;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Session;
using RoomToRentRadar.Client.Adapters.Utilities;
using RoomToRentRadar.Converters;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Auth.Core;
using RoomToRentRadar.Services.Navigation.Core;
using RoomToRentRadar.Services.Notifications.Core;

namespace RoomToRentRadar.PageModels;

/// <summary>Display item for a single row in the SCR-ACC-03 language picker sheet (US15).</summary>
public sealed record LanguageOptionItem(
    string Code,
    string Badge,
    string Name,
    string SampleText,
    bool IsSelected,
    string AutomationId,
    string A11yText);

public sealed record ThemeOptionItem(
    string Code,
    string IconGlyph,
    string Name,
    string Description,
    bool IsSelected,
    string AutomationId,
    string A11yText);

public partial class AccountPageModel : ObservableObject
{
    private const long SampleAmountVnd = 2_500_000L;
    private static readonly DateOnly SampleDate = new(2026, 11, 15);

    private readonly IAuthGateway _authGateway;
    private readonly ISessionStore _sessionStore;
    private readonly INavigationService? _navigation;
    private readonly ICampusSelectionService? _campusSelection;
    private readonly INotificationBadgeService? _notificationBadgeService;
    private readonly IPushRegistrationCoordinator? _pushRegistrationCoordinator;
    private readonly ITermsAcceptanceCoordinator? _termsCoordinator;
    private readonly ILanguageService? _languageService;
    private readonly IThemeService? _themeService;
    private string _fallbackThemeCode = ThemeCodes.System;
    private bool _suppressPushToggleSync;

    [ObservableProperty]
    public partial string DisplayName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Initials { get; set; } = "ST";

    [ObservableProperty]
    public partial string Email { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string RoleBadgeText { get; set; } = AppResources.GetString("Role_Guest");

    [ObservableProperty]
    public partial string CampusName { get; set; } = "ICTU";

    [ObservableProperty]
    public partial string LanguageName { get; set; } =
        GetLanguageDisplayName(AppResources.Culture ?? System.Globalization.CultureInfo.CurrentUICulture);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AppearanceRowDescription))]
    public partial string ThemeName { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSavedSearches))]
    public partial int SavedSearchesCount { get; set; } = 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotifications))]
    public partial string NotificationsCount { get; set; } = string.Empty;

    public bool HasSavedSearches => SavedSearchesCount > 0;
    public bool HasNotifications => !string.IsNullOrWhiteSpace(NotificationsCount);

    [ObservableProperty]
    public partial bool IsPushNotificationsEnabled { get; set; } = true;

    [ObservableProperty]
    public partial bool IsBusy { get; set; } = false;

    [ObservableProperty]
    public partial bool IsLanguageSheetOpen { get; set; } = false;

    [ObservableProperty]
    public partial IReadOnlyList<LanguageOptionItem> LanguageOptions { get; set; } = Array.Empty<LanguageOptionItem>();

    [ObservableProperty]
    public partial bool IsThemeSheetOpen { get; set; } = false;

    [ObservableProperty]
    public partial IReadOnlyList<ThemeOptionItem> ThemeOptions { get; set; } = Array.Empty<ThemeOptionItem>();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAuthenticated))]
    public partial bool IsGuest { get; set; } = true;

    public bool IsAuthenticated => !IsGuest;

    public string TitleText => AppResources.GetString("Account_Title");
    public string GuestWelcomeTitleText => AppResources.GetString("Account_Guest_WelcomeTitle");
    public string GuestWelcomeMessageText => AppResources.GetString("Account_Guest_WelcomeMessage");
    public string GuestSignInText => AppResources.GetString("Account_Guest_SignIn");
    public string GuestRegisterText => AppResources.GetString("Account_Guest_Register");
    public string ItemMyCampusText => AppResources.GetString("Account_Item_MyCampus");
    public string ItemLanguageText => AppResources.GetString("Account_Item_Language");
    public string ItemAppearanceText => AppResources.GetString("Account_Item_Appearance");
    public string AppearanceRowDescription => $"{ItemAppearanceText}: {ThemeName}";
    public string ItemPersonalDetailsText => AppResources.GetString("Account_Item_PersonalDetails");
    public string ItemSavedSearchesText => AppResources.GetString("Account_Item_SavedSearches");
    public string ItemNotificationsText => AppResources.GetString("Account_Item_Notifications");
    public string ItemMyReportsText => AppResources.GetString("Account_Item_MyReports");
    public string ItemHelpText => AppResources.GetString("Account_Item_Help");
    public string ItemPushNotificationsText => AppResources.GetString("Account_Item_PushNotifications");
    public string ItemSignOutText => AppResources.GetString("Account_Item_SignOut");
    public string FooterCopyrightText => AppResources.GetString("Account_Footer_Copyright");
    public string LanguageSheetTitleText => AppResources.GetString("Language_Sheet_Title");
    public string LanguageSheetSubtitleText => AppResources.GetString("Language_Sheet_Subtitle");
    public string LanguageSheetCloseA11yText => AppResources.GetString("Language_Sheet_Close_A11y");
    public string ThemeSheetTitleText => AppResources.GetString("Theme_Sheet_Title");
    public string ThemeSheetSubtitleText => AppResources.GetString("Theme_Sheet_Subtitle");
    public string ThemeSheetCloseA11yText => AppResources.GetString("Theme_Sheet_Close_A11y");

    public Func<string, Task>? NavigateOverride { get; set; }
    public Func<string, string, string, Task>? DisplayAlertOverride { get; set; }

    private string? _currentUserRole;
    private bool _currentUserIsVerified;
    private string? _currentUserAuthProvider;

    public AccountPageModel(
        IAuthGateway authGateway,
        ISessionStore sessionStore,
        INavigationService? navigation = null,
        ICampusSelectionService? campusSelection = null,
        INotificationBadgeService? notificationBadgeService = null,
        IPushRegistrationCoordinator? pushRegistrationCoordinator = null,
        ITermsAcceptanceCoordinator? termsCoordinator = null,
        ILanguageService? languageService = null,
        IThemeService? themeService = null)
    {
        _authGateway = authGateway ?? throw new ArgumentNullException(nameof(authGateway));
        _sessionStore = sessionStore ?? throw new ArgumentNullException(nameof(sessionStore));
        _navigation = navigation;
        _campusSelection = campusSelection;
        _notificationBadgeService = notificationBadgeService;
        _pushRegistrationCoordinator = pushRegistrationCoordinator;
        _termsCoordinator = termsCoordinator;
        _languageService = languageService;
        _themeService = themeService;

        if (_campusSelection != null)
        {
            _ = new WeakCampusSubscription(this, _campusSelection);
            RefreshCampusName();
        }

        if (_notificationBadgeService != null)
        {
            _ = new WeakNotificationBadgeSubscription(this, _notificationBadgeService);
            RefreshNotificationsCount();
        }

        if (_pushRegistrationCoordinator != null)
        {
            SetPushToggleSilently(_pushRegistrationCoordinator.IsPushEnabled);
        }

        if (_languageService != null)
        {
            _ = new WeakLanguageSubscription(this, _languageService);
            LanguageName = GetLanguageDisplayName(new CultureInfo(LanguageCodes.ToCultureName(_languageService.CurrentLanguage)));
        }

        if (_themeService != null)
        {
            _ = new WeakThemeSubscription(this, _themeService);
        }

        RefreshLanguageOptions();
        RefreshThemeState();
        _ = new WeakLocalizationSubscription<AccountPageModel>(this, static vm => vm.OnLocalizationChanged());
    }

    private void OnLocalizationChanged()
    {
        var culture = AppResources.Culture ?? System.Globalization.CultureInfo.CurrentUICulture;
        ApplyCultureMetadata(culture);
        RefreshLanguageOptions();
        RefreshThemeState();

        OnPropertyChanged(nameof(TitleText));
        OnPropertyChanged(nameof(GuestWelcomeTitleText));
        OnPropertyChanged(nameof(GuestWelcomeMessageText));
        OnPropertyChanged(nameof(GuestSignInText));
        OnPropertyChanged(nameof(GuestRegisterText));
        OnPropertyChanged(nameof(ItemMyCampusText));
        OnPropertyChanged(nameof(ItemLanguageText));
        OnPropertyChanged(nameof(ItemAppearanceText));
        OnPropertyChanged(nameof(AppearanceRowDescription));
        OnPropertyChanged(nameof(ItemPersonalDetailsText));
        OnPropertyChanged(nameof(ItemSavedSearchesText));
        OnPropertyChanged(nameof(ItemNotificationsText));
        OnPropertyChanged(nameof(ItemMyReportsText));
        OnPropertyChanged(nameof(ItemHelpText));
        OnPropertyChanged(nameof(ItemPushNotificationsText));
        OnPropertyChanged(nameof(ItemSignOutText));
        OnPropertyChanged(nameof(FooterCopyrightText));
        OnPropertyChanged(nameof(LanguageSheetTitleText));
        OnPropertyChanged(nameof(LanguageSheetSubtitleText));
        OnPropertyChanged(nameof(LanguageSheetCloseA11yText));
        OnPropertyChanged(nameof(ThemeSheetTitleText));
        OnPropertyChanged(nameof(ThemeSheetSubtitleText));
        OnPropertyChanged(nameof(ThemeSheetCloseA11yText));
    }

    public async Task InitializeAsync()
    {
        // 1. Load instantly from cached profile in secure store
        var user = await _sessionStore.GetCachedUserProfileAsync();
        if (user != null)
        {
            ApplyUserProfile(user);
        }
        else
        {
            IsGuest = true;
            RoleBadgeText = AppResources.GetString("Role_Guest");
        }

        // 2. Refresh asynchronously from Backend API /api/auth/me if online
        try
        {
            var token = await _sessionStore.GetAccessTokenAsync();
            if (!string.IsNullOrWhiteSpace(token))
            {
                var latestProfile = await _authGateway.GetCurrentUserProfileAsync(token);
                if (latestProfile != null)
                {
                    ApplyUserProfile(latestProfile);
                }
            }
        }
        catch (Exception ex)
        {
            // Offline or network error: gracefully keep cached profile
            Trace.TraceWarning("Account profile refresh failed: {0}", ex.Message);
        }

        await LoadCampusAsync();
        await LoadLanguageAsync();

        if (_pushRegistrationCoordinator != null)
        {
            SetPushToggleSilently(_pushRegistrationCoordinator.IsPushEnabled);
        }

        if (_notificationBadgeService != null)
        {
            await _notificationBadgeService.RefreshUnreadCountAsync();
            RefreshNotificationsCount();
        }
    }

    // BR-CMP-02 / UC-02 A1: reconcile with the profile, then resolve the campus short name.
    private async Task LoadCampusAsync()
    {
        if (_campusSelection == null)
        {
            return;
        }

        try
        {
            await _campusSelection.SynchronizeAsync();
            await _campusSelection.GetCampusesAsync();
        }
        catch (Exception ex)
        {
            // Offline: the stored campus id is still shown.
            Trace.TraceWarning("Campus refresh failed: {0}", ex.Message);
        }

        RefreshCampusName();
    }

    private void RefreshCampusName()
    {
        if (_campusSelection != null)
        {
            CampusName = _campusSelection.SelectedCampus?.ShortName ?? _campusSelection.SelectedCampusId;
        }
    }

    // BR-I18N-02: reconcile saved language with the signed-in profile when Account opens.
    private async Task LoadLanguageAsync()
    {
        if (_languageService == null)
        {
            return;
        }

        await SynchronizeLanguageSafelyAsync();
        RefreshLanguageFromService();
    }

    private async Task SynchronizeLanguageSafelyAsync()
    {
        if (_languageService == null)
        {
            return;
        }

        try
        {
            await _languageService.SynchronizeAsync();
        }
        catch (Exception ex)
        {
            Trace.TraceWarning("Language sync failed: {0}", ex.Message);
        }
    }

    private void RefreshLanguageFromService()
    {
        if (_languageService != null)
        {
            var culture = new CultureInfo(LanguageCodes.ToCultureName(_languageService.CurrentLanguage));
            ApplyCultureMetadata(culture);
        }

        RefreshLanguageOptions();
    }

    public void ApplyUserProfile(UserProfileDto user)
    {
        _currentUserRole = user.Role;
        _currentUserIsVerified = user.IsVerified;
        _currentUserAuthProvider = user.AuthProvider;

        DisplayName = !string.IsNullOrWhiteSpace(user.FullName) ? user.FullName : user.Email;
        Email = user.Email;
        Initials = ComputeInitials(DisplayName);
        RoleBadgeText = FormatRoleBadge(user.Role, user.IsVerified, user.AuthProvider, GetCurrentLanguageCode());
        IsGuest = false;
    }

    public static string ComputeInitials(string? name) =>
        UserProfileFormatter.ComputeInitials(name);

    public static string FormatRoleBadge(string? role, bool isVerified = false, string? authProvider = null, string? language = null) =>
        UserProfileFormatter.FormatRoleBadge(role, isVerified, authProvider, language);

    private string GetCurrentLanguageCode() =>
        LanguageName.Equals("Tiếng Việt", StringComparison.OrdinalIgnoreCase) ? "vi-VN" : "en-US";

    [RelayCommand]
    private async Task SignOutAsync()
    {
        if (IsBusy) return;

        try
        {
            IsBusy = true;

            // 1. Retrieve stored tokens
            var refreshToken = await _sessionStore.GetRefreshTokenAsync();
            var accessToken = await _sessionStore.GetAccessTokenAsync();

            // 2. Unregister device push token while bearer token is still valid (ADR-010)
            if (_pushRegistrationCoordinator != null)
            {
                await _pushRegistrationCoordinator.UnregisterOnSignOutAsync();
            }

            // 3. Connect to Backend Logout API: POST /api/auth/revoke
            if (!string.IsNullOrWhiteSpace(refreshToken))
            {
                try
                {
                    var revokeRequest = new RevokeTokenRequest(refreshToken);
                    await _authGateway.RevokeTokenAsync(revokeRequest, accessToken);
                }
                catch (Exception)
                {
                    // Fail-safe: Even if server or network fails, proceed to clear local store
                    // to prevent locking the user out on this device.
                }
            }
        }
        finally
        {
            // 4. Purge device credentials & session profile
            await _sessionStore.ClearSessionAsync();
            _notificationBadgeService?.Clear();
            NotificationsCount = string.Empty;
            _currentUserRole = null;
            _currentUserIsVerified = false;
            _currentUserAuthProvider = null;
            IsGuest = true;
            DisplayName = string.Empty;
            Email = string.Empty;
            Initials = "ST";
            RoleBadgeText = AppResources.GetString("Role_Guest", new System.Globalization.CultureInfo(GetCurrentLanguageCode()));
            IsBusy = false;

            // 4. Return to the guest tab set (T00.15 AC-4: //explore)
            if (_navigation != null)
            {
                await _navigation.SignOutToGuestAsync();
            }
            else
            {
                await NavigateToRouteAsync("//" + AppRoutes.Explore);
            }
        }
    }

    [RelayCommand]
    private async Task SignInAsync()
    {
        await NavigateToRouteAsync("//" + AppRoutes.Login);
    }

    [RelayCommand]
    private async Task RegisterAsync()
    {
        await NavigateToRouteAsync(AppRoutes.RoleSelection);
    }

    [RelayCommand]
    private async Task NavigateCampusAsync()
    {
        await NavigateToRouteAsync(AppRoutes.AccountCampus);
    }

    [RelayCommand]
    private void OpenLanguageSheet()
    {
        IsThemeSheetOpen = false;
        RefreshLanguageOptions();
        IsLanguageSheetOpen = true;
    }

    [RelayCommand]
    private void SelectLanguage(string? code)
    {
        if (!LanguageCodes.TryNormalize(code, out var normalized))
        {
            return;
        }

        if (_languageService != null)
        {
            _languageService.ChangeLanguage(normalized);
            ApplyCultureMetadata(new CultureInfo(LanguageCodes.ToCultureName(normalized)));
            RefreshLanguageOptions();
            IsLanguageSheetOpen = false;
            _ = SynchronizeLanguageSafelyAsync();
            return;
        }

        SwitchLanguage(LanguageCodes.ToCultureName(normalized));
        IsLanguageSheetOpen = false;
    }

    [RelayCommand]
    private void CloseLanguageSheet()
    {
        IsLanguageSheetOpen = false;
    }

    [RelayCommand]
    private void OpenThemeSheet()
    {
        IsLanguageSheetOpen = false;
        RefreshThemeState();
        IsThemeSheetOpen = true;
    }

    [RelayCommand]
    private void SelectTheme(string? code)
    {
        if (!ThemeCodes.TryNormalize(code, out var normalized))
        {
            return;
        }

        if (_themeService != null)
        {
            _themeService.ChangeTheme(normalized);
        }
        else
        {
            _fallbackThemeCode = normalized;
        }

        RefreshThemeState();
        IsThemeSheetOpen = false;
    }

    [RelayCommand]
    private void CloseThemeSheet()
    {
        IsThemeSheetOpen = false;
    }

    private void RefreshThemeState()
    {
        var currentCode = _themeService?.CurrentTheme ?? _fallbackThemeCode;
        var uiCulture = AppResources.Culture ?? CultureInfo.CurrentUICulture;

        ThemeName = GetThemeDisplayName(currentCode, uiCulture);
        ThemeOptions =
        [
            BuildThemeOption(
                ThemeCodes.System,
                FluentUI.dark_theme_24_regular,
                AppResources.GetString("Theme_Option_System", uiCulture),
                AppResources.GetString("Theme_Option_System_Desc", uiCulture),
                string.Equals(currentCode, ThemeCodes.System, StringComparison.Ordinal),
                "ThemeRowSystem",
                uiCulture),
            BuildThemeOption(
                ThemeCodes.Light,
                FluentUI.brightness_high_24_regular,
                AppResources.GetString("Theme_Option_Light", uiCulture),
                AppResources.GetString("Theme_Option_Light_Desc", uiCulture),
                string.Equals(currentCode, ThemeCodes.Light, StringComparison.Ordinal),
                "ThemeRowLight",
                uiCulture),
            BuildThemeOption(
                ThemeCodes.Dark,
                FluentUI.weather_moon_24_regular,
                AppResources.GetString("Theme_Option_Dark", uiCulture),
                AppResources.GetString("Theme_Option_Dark_Desc", uiCulture),
                string.Equals(currentCode, ThemeCodes.Dark, StringComparison.Ordinal),
                "ThemeRowDark",
                uiCulture)
        ];
    }

    private static ThemeOptionItem BuildThemeOption(
        string code,
        string iconGlyph,
        string name,
        string description,
        bool isSelected,
        string automationId,
        CultureInfo uiCulture)
    {
        var a11yFormat = AppResources.GetString(
            isSelected ? "Theme_Option_Selected_A11y" : "Theme_Option_NotSelected_A11y",
            uiCulture);
        var a11yText = string.Format(uiCulture, a11yFormat, name);
        return new ThemeOptionItem(code, iconGlyph, name, description, isSelected, automationId, a11yText);
    }

    private static string GetThemeDisplayName(string themeCode, CultureInfo culture) => themeCode switch
    {
        ThemeCodes.Light => AppResources.GetString("Theme_Option_Light", culture),
        ThemeCodes.Dark => AppResources.GetString("Theme_Option_Dark", culture),
        _ => AppResources.GetString("Theme_Option_System", culture)
    };

    public void SwitchLanguage(string cultureCode)
    {
        if (_languageService != null && LanguageCodes.TryNormalize(cultureCode, out var normalized))
        {
            _languageService.ChangeLanguage(normalized);
            ApplyCultureMetadata(new CultureInfo(LanguageCodes.ToCultureName(normalized)));
            RefreshLanguageOptions();
            return;
        }

        var culture = new CultureInfo(cultureCode);
        LocalizedStrings.Instance.SetCulture(culture);
        ApplyCultureMetadata(culture);
        RefreshLanguageOptions();
    }

    private void RefreshLanguageOptions()
    {
        var currentCode = _languageService?.CurrentLanguage
            ?? LanguageCodes.FromDeviceCulture(AppResources.Culture ?? CultureInfo.CurrentUICulture);
        var uiCulture = AppResources.Culture ?? CultureInfo.CurrentUICulture;

        LanguageOptions =
        [
            BuildLanguageOption(
                LanguageCodes.English,
                "EN",
                AppResources.GetString("Language_Option_English", CultureFormatting.EnglishCulture),
                CultureFormatting.EnglishCulture,
                string.Equals(currentCode, LanguageCodes.English, StringComparison.OrdinalIgnoreCase),
                "LanguageRowEn",
                uiCulture),
            BuildLanguageOption(
                LanguageCodes.Vietnamese,
                "VI",
                AppResources.GetString("Language_Option_Vietnamese", CultureFormatting.VietnameseCulture),
                CultureFormatting.VietnameseCulture,
                string.Equals(currentCode, LanguageCodes.Vietnamese, StringComparison.OrdinalIgnoreCase),
                "LanguageRowVi",
                uiCulture)
        ];
    }

    private static LanguageOptionItem BuildLanguageOption(
        string code,
        string badge,
        string name,
        CultureInfo rowCulture,
        bool isSelected,
        string automationId,
        CultureInfo uiCulture)
    {
        var sampleText =
            $"{CultureFormatting.FormatCurrency(SampleAmountVnd, rowCulture)} · {CultureFormatting.FormatDate(SampleDate, rowCulture)}";
        var a11yFormat = AppResources.GetString(
            isSelected ? "Language_Option_Selected_A11y" : "Language_Option_NotSelected_A11y",
            uiCulture);
        var a11yText = string.Format(uiCulture, a11yFormat, name);
        return new LanguageOptionItem(code, badge, name, sampleText, isSelected, automationId, a11yText);
    }

    private void ApplyCultureMetadata(System.Globalization.CultureInfo culture)
    {
        var cultureCode = culture.Name;
        LanguageName = GetLanguageDisplayName(culture);

        if (IsGuest)
        {
            RoleBadgeText = AppResources.GetString("Role_Guest", culture);
        }
        else
        {
            RoleBadgeText = FormatRoleBadge(_currentUserRole, _currentUserIsVerified, _currentUserAuthProvider, cultureCode);
        }
    }

    private static string GetLanguageDisplayName(System.Globalization.CultureInfo culture) =>
        culture.Name.StartsWith("vi", StringComparison.OrdinalIgnoreCase) ? "Tiếng Việt" : "English";

    [RelayCommand]
    private async Task NavigatePersonalDetailsAsync()
    {
        var title = GetLocalizedString("Account_Alert_PersonalDetailsTitle", "Personal Details");
        var template = GetLocalizedString("Account_Alert_PersonalDetailsMessage", "Name: {0}\nEmail: {1}\nRole: {2}");
        var message = string.Format(template, DisplayName, Email, RoleBadgeText);
        var ok = GetLocalizedString("Common_Ok", "OK");
        await ShowAlertAsync(title, message, ok);
    }

    [RelayCommand]
    private async Task NavigateSavedSearchesAsync()
    {
        await NavigateToRouteAsync(AppRoutes.SavedSearches);
    }

    [RelayCommand]
    private async Task NavigateNotificationsAsync()
    {
        await NavigateToRouteAsync(AppRoutes.Notifications);
    }

    [RelayCommand]
    private async Task NavigateMyReportsAsync()
    {
        await NavigateToRouteAsync(AppRoutes.MyReports);
    }

    [RelayCommand]
    private async Task NavigateHelpAsync()
    {
        _termsCoordinator?.PrepareForViewOnly();
        await NavigateToRouteAsync(AppRoutes.TermsAndPrivacy);
    }

    private static string GetLocalizedString(string key, string fallback)
    {
        try
        {
            var value = RoomToRentRadar.Resources.Strings.LocalizedStrings.Instance[key];
            return !string.IsNullOrWhiteSpace(value) && !value.StartsWith("[", StringComparison.Ordinal)
                ? value
                : fallback;
        }
        catch (Exception ex)
        {
            Trace.TraceWarning("Localized string lookup failed for key '{0}': {1}", key, ex.Message);
            return fallback;
        }
    }

    private async Task NavigateToRouteAsync(string route)
    {
        if (NavigateOverride != null)
        {
            await NavigateOverride(route);
            return;
        }

        if (_navigation != null)
        {
            await _navigation.GoToAsync(route);
        }
    }

    private async Task ShowAlertAsync(string title, string message, string cancel)
    {
        if (DisplayAlertOverride != null)
        {
            await DisplayAlertOverride(title, message, cancel);
            return;
        }

#if !UNIT_TESTS
        if (Microsoft.Maui.Controls.Shell.Current != null)
        {
            await Microsoft.Maui.Controls.Shell.Current.DisplayAlertAsync(title, message, cancel);
        }
#endif
    }

    partial void OnIsPushNotificationsEnabledChanged(bool value)
    {
        if (_suppressPushToggleSync || _pushRegistrationCoordinator == null)
        {
            return;
        }

        _ = SetPushNotificationsEnabledAsync(value);
    }

    public async Task SetPushNotificationsEnabledAsync(bool enabled)
    {
        if (_pushRegistrationCoordinator == null)
        {
            SetPushToggleSilently(enabled);
            return;
        }

        var effective = await _pushRegistrationCoordinator.SetPushEnabledAsync(enabled);
        SetPushToggleSilently(effective);

        if (enabled && _pushRegistrationCoordinator.LastPermissionDenied)
        {
            var title = GetLocalizedString("Account_Item_PushNotifications", "Push notifications");
            var message = GetLocalizedString(
                "Notifications_PushPermissionDeniedHint",
                "Notification permission was denied. Alerts will still appear in your in-app inbox.");
            var ok = GetLocalizedString("Common_Ok", "OK");
            await ShowAlertAsync(title, message, ok);
        }
    }

    private void SetPushToggleSilently(bool value)
    {
        _suppressPushToggleSync = true;
        try
        {
            IsPushNotificationsEnabled = value;
        }
        finally
        {
            _suppressPushToggleSync = false;
        }
    }

    private void RefreshNotificationsCount()
    {
        var count = _notificationBadgeService?.UnreadCount ?? 0;
        NotificationsCount = count switch
        {
            <= 0 => string.Empty,
            > 99 => "99+",
            _ => count.ToString(System.Globalization.CultureInfo.InvariantCulture)
        };
    }

    private sealed class WeakNotificationBadgeSubscription
    {
        private readonly WeakReference<AccountPageModel> _target;
        private readonly INotificationBadgeService _service;

        public WeakNotificationBadgeSubscription(AccountPageModel target, INotificationBadgeService service)
        {
            _target = new WeakReference<AccountPageModel>(target);
            _service = service;
            _service.UnreadCountChanged += OnUnreadCountChanged;
        }

        private void OnUnreadCountChanged(object? sender, EventArgs e)
        {
            if (_target.TryGetTarget(out var target))
                target.RefreshNotificationsCount();
            else
                _service.UnreadCountChanged -= OnUnreadCountChanged;
        }
    }

    /// <summary>Keeps the singleton campus service from rooting this transient PageModel.</summary>
    private sealed class WeakCampusSubscription
    {
        private readonly WeakReference<AccountPageModel> _target;
        private readonly ICampusSelectionService _service;

        public WeakCampusSubscription(AccountPageModel target, ICampusSelectionService service)
        {
            _target = new WeakReference<AccountPageModel>(target);
            _service = service;
            _service.SelectedCampusChanged += OnSelectedCampusChanged;
        }

        private void OnSelectedCampusChanged(object? sender, EventArgs e)
        {
            if (_target.TryGetTarget(out var target))
                target.RefreshCampusName();
            else
                _service.SelectedCampusChanged -= OnSelectedCampusChanged;
        }
    }

    /// <summary>Keeps the singleton language service from rooting this transient PageModel.</summary>
    private sealed class WeakLanguageSubscription
    {
        private readonly WeakReference<AccountPageModel> _target;
        private readonly ILanguageService _service;

        public WeakLanguageSubscription(AccountPageModel target, ILanguageService service)
        {
            _target = new WeakReference<AccountPageModel>(target);
            _service = service;
            _service.LanguageChanged += OnLanguageChanged;
        }

        private void OnLanguageChanged(object? sender, EventArgs e)
        {
            if (_target.TryGetTarget(out var target))
                target.RefreshLanguageFromService();
            else
                _service.LanguageChanged -= OnLanguageChanged;
        }
    }

    /// <summary>Keeps the singleton theme service from rooting this transient PageModel.</summary>
    private sealed class WeakThemeSubscription
    {
        private readonly WeakReference<AccountPageModel> _target;
        private readonly IThemeService _service;

        public WeakThemeSubscription(AccountPageModel target, IThemeService service)
        {
            _target = new WeakReference<AccountPageModel>(target);
            _service = service;
            _service.ThemeChanged += OnThemeChanged;
        }

        private void OnThemeChanged(object? sender, EventArgs e)
        {
            if (_target.TryGetTarget(out var target))
                target.RefreshThemeState();
            else
                _service.ThemeChanged -= OnThemeChanged;
        }
    }
}
