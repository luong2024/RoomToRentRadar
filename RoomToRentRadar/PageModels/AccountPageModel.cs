using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Utilities;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Auth.Core;
using RoomToRentRadar.Services.Navigation.Core;
using RoomToRentRadar.Services.Notifications.Core;

namespace RoomToRentRadar.PageModels;

public partial class AccountPageModel : ObservableObject
{
    private readonly IAuthGateway _authGateway;
    private readonly ISessionStore _sessionStore;
    private readonly INavigationService? _navigation;
    private readonly ICampusSelectionService? _campusSelection;
    private readonly INotificationBadgeService? _notificationBadgeService;
    private readonly IPushRegistrationCoordinator? _pushRegistrationCoordinator;
    private readonly ITermsAcceptanceCoordinator? _termsCoordinator;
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
    public string ItemPersonalDetailsText => AppResources.GetString("Account_Item_PersonalDetails");
    public string ItemSavedSearchesText => AppResources.GetString("Account_Item_SavedSearches");
    public string ItemNotificationsText => AppResources.GetString("Account_Item_Notifications");
    public string ItemHelpText => AppResources.GetString("Account_Item_Help");
    public string ItemPushNotificationsText => AppResources.GetString("Account_Item_PushNotifications");
    public string ItemSignOutText => AppResources.GetString("Account_Item_SignOut");
    public string FooterCopyrightText => AppResources.GetString("Account_Footer_Copyright");

    public Func<string, Task>? NavigateOverride { get; set; }
    public Func<string, string, string, Task>? DisplayAlertOverride { get; set; }
    public Func<string, string, string, string[], Task<string>>? DisplayActionSheetOverride { get; set; }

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
        ITermsAcceptanceCoordinator? termsCoordinator = null)
    {
        _authGateway = authGateway ?? throw new ArgumentNullException(nameof(authGateway));
        _sessionStore = sessionStore ?? throw new ArgumentNullException(nameof(sessionStore));
        _navigation = navigation;
        _campusSelection = campusSelection;
        _notificationBadgeService = notificationBadgeService;
        _pushRegistrationCoordinator = pushRegistrationCoordinator;
        _termsCoordinator = termsCoordinator;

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

        _ = new WeakLocalizationSubscription<AccountPageModel>(this, static vm => vm.OnLocalizationChanged());
    }

    private void OnLocalizationChanged()
    {
        var culture = AppResources.Culture ?? System.Globalization.CultureInfo.CurrentUICulture;
        ApplyCultureMetadata(culture);

        OnPropertyChanged(nameof(TitleText));
        OnPropertyChanged(nameof(GuestWelcomeTitleText));
        OnPropertyChanged(nameof(GuestWelcomeMessageText));
        OnPropertyChanged(nameof(GuestSignInText));
        OnPropertyChanged(nameof(GuestRegisterText));
        OnPropertyChanged(nameof(ItemMyCampusText));
        OnPropertyChanged(nameof(ItemLanguageText));
        OnPropertyChanged(nameof(ItemPersonalDetailsText));
        OnPropertyChanged(nameof(ItemSavedSearchesText));
        OnPropertyChanged(nameof(ItemNotificationsText));
        OnPropertyChanged(nameof(ItemHelpText));
        OnPropertyChanged(nameof(ItemPushNotificationsText));
        OnPropertyChanged(nameof(ItemSignOutText));
        OnPropertyChanged(nameof(FooterCopyrightText));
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
    private async Task NavigateLanguageAsync()
    {
        var title = AppResources.GetString("Account_Language_PromptTitle");
        var cancel = AppResources.GetString("Common_Cancel");
        const string optEn = "English (en-US)";
        const string optVi = "Tiếng Việt (vi-VN)";

        string? result = null;
        if (DisplayActionSheetOverride != null)
        {
            result = await DisplayActionSheetOverride(title, cancel, null!, new[] { optEn, optVi });
        }
#if !UNIT_TESTS
        else if (Microsoft.Maui.Controls.Shell.Current != null)
        {
            result = await Microsoft.Maui.Controls.Shell.Current.DisplayActionSheetAsync(title, cancel, null, optEn, optVi);
        }
#endif

        if (string.Equals(result, optVi, StringComparison.OrdinalIgnoreCase))
        {
            SwitchLanguage("vi-VN");
        }
        else if (string.Equals(result, optEn, StringComparison.OrdinalIgnoreCase))
        {
            SwitchLanguage("en-US");
        }
    }

    public void SwitchLanguage(string cultureCode)
    {
        var culture = new System.Globalization.CultureInfo(cultureCode);
        RoomToRentRadar.Resources.Strings.LocalizedStrings.Instance.SetCulture(culture);
        ApplyCultureMetadata(culture);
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
}
