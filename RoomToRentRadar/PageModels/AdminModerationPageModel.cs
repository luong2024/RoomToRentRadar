using System.Collections.ObjectModel;
using System.Globalization;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Device.Core;
using RoomToRentRadar.Services.Navigation.Core;
using ViewState = RoomToRentRadar.PageModels.Base.ViewState;

namespace RoomToRentRadar.PageModels;

/// <summary>
/// Active tab in SCR-ADM-01 Moderation Hub (US19 / T19.2: UC-40 Landlords, UC-45 Users).
/// </summary>
public enum AdminModerationTab
{
    Landlords = 0,
    Users = 1
}

/// <summary>
/// Display item for a pending landlord registration in SCR-ADM-01 › Landlords (AC1, AC2).
/// </summary>
public sealed partial class PendingLandlordItemModel : ObservableObject
{
    public string Id { get; }
    public string FullName { get; }
    public string Email { get; }
    public string PhoneNumber { get; }
    public DateTime CreatedAtUtc { get; }
    public int Version { get; }
    public bool HasPhoneNumber => !string.IsNullOrWhiteSpace(PhoneNumber);

    [ObservableProperty]
    public partial string RegisteredDateText { get; set; } = string.Empty;

    public PendingLandlordItemModel(PendingLandlordDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);
        Id = dto.Id;
        FullName = dto.FullName;
        Email = dto.Email;
        PhoneNumber = dto.PhoneNumber;
        CreatedAtUtc = dto.CreatedAtUtc;
        Version = dto.Version;
        RefreshLocalizedText();
    }

    public void RefreshLocalizedText()
    {
        var formattedDate = AdminFormatting.FormatDate(CreatedAtUtc);
        RegisteredDateText = string.Format(
            CultureInfo.CurrentCulture,
            AppResources.GetString("AdminMod_RegisteredOn"),
            formattedDate);
    }
}

/// <summary>
/// Display item for a user row in SCR-ADM-01 › Users (AC3, UC-45).
/// </summary>
public sealed partial class AdminUserListItemModel : ObservableObject
{
    public string Id { get; }
    public string FullName { get; }
    public string Email { get; }
    public string? PhoneNumber { get; }
    public UserRole Role { get; }
    public bool IsVerified { get; }
    public LandlordVerificationStatus? LandlordVerificationStatus { get; }
    public bool IsLocked { get; }
    public bool IsLockedByAdmin { get; }
    public DateTime CreatedAtUtc { get; }
    public int Version { get; }

    public bool HasPhoneNumber => !string.IsNullOrWhiteSpace(PhoneNumber);

    [ObservableProperty]
    public partial string RoleLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StatusLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string CreatedDateText { get; set; } = string.Empty;

    public AdminUserListItemModel(AdminUserSummaryDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);
        Id = dto.Id;
        FullName = dto.FullName;
        Email = dto.Email;
        PhoneNumber = dto.PhoneNumber;
        Role = dto.Role;
        IsVerified = dto.IsVerified;
        LandlordVerificationStatus = dto.LandlordVerificationStatus;
        IsLocked = dto.IsLocked;
        IsLockedByAdmin = dto.IsLockedByAdmin;
        CreatedAtUtc = dto.CreatedAtUtc;
        Version = dto.Version;
        RefreshLocalizedText();
    }

    public void RefreshLocalizedText()
    {
        RoleLabel = AdminFormatting.GetRoleLabel(Role);
        StatusLabel = AdminFormatting.GetUserStatusLabel(IsLocked, Role, LandlordVerificationStatus, IsVerified);
        CreatedDateText = AdminFormatting.FormatDate(CreatedAtUtc);
    }
}

internal static class AdminFormatting
{
    public static string FormatDate(DateTime utcDate)
    {
        var culture = CultureInfo.CurrentCulture;
        var local = utcDate.Kind == DateTimeKind.Utc ? utcDate.ToLocalTime() : utcDate;
        return culture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase)
            ? local.ToString("dd/MM/yyyy", culture)
            : local.ToString("dd MMM yyyy", culture);
    }

    public static string FormatDateTime(DateTime utcDate)
    {
        var culture = CultureInfo.CurrentCulture;
        var local = utcDate.Kind == DateTimeKind.Utc ? utcDate.ToLocalTime() : utcDate;
        return culture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase)
            ? local.ToString("dd/MM/yyyy HH:mm", culture)
            : local.ToString("dd MMM yyyy HH:mm", culture);
    }

    public static string GetAuthProviderLabel(AuthProvider provider) => provider switch
    {
        AuthProvider.Local => AppResources.GetString("AdminUser_AuthProvider_Local"),
        AuthProvider.Google => AppResources.GetString("AdminUser_AuthProvider_Google"),
        _ => provider.ToString()
    };

    public static string GetRoleLabel(UserRole role) => role switch
    {
        UserRole.Student => AppResources.GetString("AdminMod_Filter_Role_Student"),
        UserRole.Landlord => AppResources.GetString("AdminMod_Filter_Role_Landlord"),
        UserRole.Admin => AppResources.GetString("AdminMod_Filter_Role_Admin"),
        _ => role.ToString()
    };

    public static string GetUserStatusLabel(
        bool isLocked,
        UserRole role,
        LandlordVerificationStatus? verificationStatus,
        bool isVerified)
    {
        if (isLocked)
        {
            return AppResources.GetString("AdminMod_Status_Locked");
        }

        if (role == UserRole.Landlord)
        {
            if (verificationStatus == LandlordVerificationStatus.Pending || (!isVerified && verificationStatus is null))
            {
                return AppResources.GetString("AdminMod_Status_Pending");
            }

            if (verificationStatus == LandlordVerificationStatus.Rejected)
            {
                return AppResources.GetString("AdminMod_Status_Rejected");
            }

            return AppResources.GetString("AdminMod_Status_Verified");
        }

        return AppResources.GetString("AdminMod_Status_Active");
    }

    public static bool IsConcurrencyOrStateError(ApiException ex) =>
        ex.StatusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.Conflict
        || string.Equals(ex.ErrorCode, "ETAG_MISMATCH", StringComparison.Ordinal)
        || string.Equals(ex.ErrorCode, "CONCURRENCY_CONFLICT", StringComparison.Ordinal)
        || string.Equals(ex.ErrorCode, "INVALID_STATE_TRANSITION", StringComparison.Ordinal);
}

internal sealed class WeakAdminSessionSubscription<TTarget> where TTarget : class
{
    private readonly WeakReference<TTarget> _target;
    private readonly IAppSession _session;
    private readonly Action<TTarget, bool> _onSessionChanged;
    private readonly SynchronizationContext? _syncContext;

    public WeakAdminSessionSubscription(
        TTarget target,
        IAppSession session,
        Action<TTarget, bool> onSessionChanged)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(onSessionChanged);

        _target = new WeakReference<TTarget>(target);
        _session = session;
        _onSessionChanged = onSessionChanged;
        _syncContext = SynchronizationContext.Current;
        _session.RoleChanged += OnRoleChanged;
        _session.SessionEnded += OnSessionEnded;
    }

    private void OnRoleChanged(object? sender, EventArgs e) => Dispatch(sessionEnded: false);

    private void OnSessionEnded(object? sender, EventArgs e) => Dispatch(sessionEnded: true);

    private void Dispatch(bool sessionEnded)
    {
        if (!_target.TryGetTarget(out var target))
        {
            _session.RoleChanged -= OnRoleChanged;
            _session.SessionEnded -= OnSessionEnded;
            return;
        }

        if (_syncContext is not null && SynchronizationContext.Current != _syncContext)
        {
            _syncContext.Post(_ =>
            {
                if (_target.TryGetTarget(out var liveTarget))
                {
                    _onSessionChanged(liveTarget, sessionEnded);
                }
            }, null);
            return;
        }

        _onSessionChanged(target, sessionEnded);
    }
}

/// <summary>
/// SCR-ADM-01 Admin Moderation Hub PageModel (US19 / T19.2, UC-40, UC-45, BR-ADM-01..04, US15).
/// </summary>
public sealed partial class AdminModerationPageModel : BasePageModel
{
    public const int DefaultPageSize = 20;
    public const int MaxReasonLength = 500;

    private readonly IAdminGateway _adminGateway;
    private readonly INavigationService _navigation;
    private readonly IDeviceActions _deviceActions;
    private readonly IAppSession? _appSession;

    private int _landlordPage = 1;
    private int _userPage = 1;
    private int _totalUsersCount;

    public ObservableCollection<PendingLandlordItemModel> PendingLandlords { get; } = [];
    public ObservableCollection<AdminUserListItemModel> Users { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLandlordsTab))]
    [NotifyPropertyChangedFor(nameof(IsUsersTab))]
    [NotifyPropertyChangedFor(nameof(EmptyTitle))]
    [NotifyPropertyChangedFor(nameof(EmptyMessage))]
    public partial AdminModerationTab ActiveTab { get; set; } = AdminModerationTab.Landlords;

    public bool IsLandlordsTab => ActiveTab == AdminModerationTab.Landlords;
    public bool IsUsersTab => ActiveTab == AdminModerationTab.Users;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LandlordsTabTitle))]
    public partial int PendingLandlordsCount { get; set; }

    public string LandlordsTabTitle => PendingLandlordsCount > 0
        ? string.Format(CultureInfo.CurrentCulture, AppResources.GetString("AdminMod_Tab_LandlordsCount"), PendingLandlordsCount)
        : AppResources.GetString("AdminMod_Tab_Landlords");

    public string UsersTabTitle => AppResources.GetString("AdminMod_Tab_Users");
    public string EmptyTitle => IsLandlordsTab
        ? AppResources.GetString("AdminMod_Landlords_EmptyTitle")
        : AppResources.GetString("AdminMod_Users_EmptyTitle");
    public string EmptyMessage => IsLandlordsTab
        ? AppResources.GetString("AdminMod_Landlords_EmptyMessage")
        : AppResources.GetString("AdminMod_Users_EmptyMessage");

    public bool IsOffline => State == ViewState.Offline;

    [ObservableProperty]
    public partial bool CanLoadMoreLandlords { get; set; }

    [ObservableProperty]
    public partial bool CanLoadMoreUsers { get; set; }

    [ObservableProperty]
    public partial bool IsBusyAction { get; set; }

    // Inline Reject Panel state (AC2, BR-ADM-01)
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRejectPanelVisible))]
    public partial PendingLandlordItemModel? RejectingLandlord { get; set; }

    public bool IsRejectPanelVisible => RejectingLandlord is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RejectReasonCounter))]
    public partial string RejectReason { get; set; } = string.Empty;

    public string RejectReasonCounter => $"{(RejectReason?.Trim().Length ?? 0)}/{MaxReasonLength}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRejectReasonError))]
    public partial string RejectReasonError { get; set; } = string.Empty;

    public bool HasRejectReasonError => !string.IsNullOrWhiteSpace(RejectReasonError);

    // Users Search & Filters (AC3, UC-45)
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSearchText))]
    public partial string SearchText { get; set; } = string.Empty;

    public bool HasSearchText => !string.IsNullOrWhiteSpace(SearchText);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRoleAll))]
    [NotifyPropertyChangedFor(nameof(IsRoleStudent))]
    [NotifyPropertyChangedFor(nameof(IsRoleLandlord))]
    [NotifyPropertyChangedFor(nameof(IsRoleAdmin))]
    public partial string? SelectedRole { get; set; }

    public bool IsRoleAll => string.IsNullOrEmpty(SelectedRole);
    public bool IsRoleStudent => string.Equals(SelectedRole, "Student", StringComparison.Ordinal);
    public bool IsRoleLandlord => string.Equals(SelectedRole, "Landlord", StringComparison.Ordinal);
    public bool IsRoleAdmin => string.Equals(SelectedRole, "Admin", StringComparison.Ordinal);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStatusAll))]
    [NotifyPropertyChangedFor(nameof(IsStatusActive))]
    [NotifyPropertyChangedFor(nameof(IsStatusLocked))]
    [NotifyPropertyChangedFor(nameof(IsStatusPendingLandlord))]
    [NotifyPropertyChangedFor(nameof(IsStatusRejectedLandlord))]
    public partial string? SelectedStatus { get; set; }

    public bool IsStatusAll => string.IsNullOrEmpty(SelectedStatus);
    public bool IsStatusActive => string.Equals(SelectedStatus, "Active", StringComparison.Ordinal);
    public bool IsStatusLocked => string.Equals(SelectedStatus, "Locked", StringComparison.Ordinal);
    public bool IsStatusPendingLandlord => string.Equals(SelectedStatus, "PendingLandlord", StringComparison.Ordinal);
    public bool IsStatusRejectedLandlord => string.Equals(SelectedStatus, "RejectedLandlord", StringComparison.Ordinal);

    // Inline feedback banner
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFeedback))]
    public partial string FeedbackMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsFeedbackError { get; set; }

    public bool HasFeedback => !string.IsNullOrWhiteSpace(FeedbackMessage);

    public AdminModerationPageModel(
        IAdminGateway adminGateway,
        INavigationService navigation,
        IDeviceActions deviceActions,
        IAppSession? appSession = null)
    {
        ArgumentNullException.ThrowIfNull(adminGateway);
        ArgumentNullException.ThrowIfNull(navigation);
        ArgumentNullException.ThrowIfNull(deviceActions);

        _adminGateway = adminGateway;
        _navigation = navigation;
        _deviceActions = deviceActions;
        _appSession = appSession;

        if (_appSession is not null)
        {
            _ = new WeakAdminSessionSubscription<AdminModerationPageModel>(
                this,
                _appSession,
                static (target, sessionEnded) => target.OnSessionChanged(sessionEnded));
        }

        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(State))
            {
                OnPropertyChanged(nameof(IsOffline));
            }
        };
    }

    public Task InitializeAsync() => LoadActiveTabAsync(isRefresh: false);

    [RelayCommand]
    private Task RefreshAsync() =>
        IsBusyAction ? Task.CompletedTask : LoadActiveTabAsync(isRefresh: true);

    [RelayCommand]
    private async Task SelectLandlordsTabAsync()
    {
        if (IsBusyAction || (ActiveTab == AdminModerationTab.Landlords && PendingLandlords.Count > 0))
        {
            return;
        }

        ActiveTab = AdminModerationTab.Landlords;
        ClearFeedback();
        await LoadLandlordsPageAsync(page: 1, append: false, isRefresh: false);
    }

    [RelayCommand]
    private async Task SelectUsersTabAsync()
    {
        if (IsBusyAction || (ActiveTab == AdminModerationTab.Users && Users.Count > 0))
        {
            return;
        }

        ActiveTab = AdminModerationTab.Users;
        CancelReject();
        ClearFeedback();
        await LoadUsersPageAsync(page: 1, append: false, isRefresh: false);
    }

    [RelayCommand]
    private async Task LoadMoreLandlordsAsync()
    {
        if (!CanLoadMoreLandlords || IsBusyAction)
        {
            return;
        }

        await LoadLandlordsPageAsync(_landlordPage + 1, append: true, isRefresh: true);
    }

    [RelayCommand]
    private async Task LoadMoreUsersAsync()
    {
        if (!CanLoadMoreUsers || IsBusyAction)
        {
            return;
        }

        await LoadUsersPageAsync(_userPage + 1, append: true, isRefresh: true);
    }

    [RelayCommand]
    private async Task CallLandlordAsync(PendingLandlordItemModel? item)
    {
        if (item is null || string.IsNullOrWhiteSpace(item.PhoneNumber))
        {
            return;
        }

        await _deviceActions.DialPhoneAsync(item.PhoneNumber);
    }

    [RelayCommand]
    private async Task ApproveLandlordAsync(PendingLandlordItemModel? item)
    {
        if (item is null || IsBusyAction)
        {
            return;
        }

        IsBusyAction = true;
        ClearFeedback();
        try
        {
            await _adminGateway.ApproveLandlordAdminAsync(item.Id, item.Version);
            PendingLandlords.Remove(item);
            PendingLandlordsCount = Math.Max(0, PendingLandlordsCount - 1);

            if (RejectingLandlord?.Id == item.Id)
            {
                CancelReject();
            }

            if (PendingLandlords.Count == 0 && PendingLandlordsCount > 0)
            {
                await LoadLandlordsPageAsync(page: 1, append: false, isRefresh: true);
            }
            else
            {
                HasContent = PendingLandlords.Count > 0;
                State = HasContent ? ViewState.Content : ViewState.Empty;
            }

            SetFeedback(
                string.Format(CultureInfo.CurrentCulture, AppResources.GetString("AdminMod_ApprovedSuccess"), item.FullName),
                isError: false);
        }
        catch (ApiException ex)
        {
            SetFeedback(ErrorMessageMapper.Map(ex, null), isError: true);
            if (AdminFormatting.IsConcurrencyOrStateError(ex))
            {
                await LoadLandlordsPageAsync(page: 1, append: false, isRefresh: true);
            }
        }
        catch (Exception ex)
        {
            SetFeedback(ErrorMessageMapper.Map(ex, null), isError: true);
        }
        finally
        {
            IsBusyAction = false;
        }
    }

    [RelayCommand]
    private void BeginRejectLandlord(PendingLandlordItemModel? item)
    {
        if (item is null || IsBusyAction)
        {
            return;
        }

        RejectingLandlord = item;
        RejectReason = string.Empty;
        RejectReasonError = string.Empty;
        ClearFeedback();
    }

    [RelayCommand]
    private void CancelReject()
    {
        RejectingLandlord = null;
        RejectReason = string.Empty;
        RejectReasonError = string.Empty;
    }

    [RelayCommand]
    private async Task ConfirmRejectLandlordAsync()
    {
        var target = RejectingLandlord;
        if (target is null || IsBusyAction)
        {
            return;
        }

        var trimmed = RejectReason?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            RejectReasonError = AppResources.GetString("AdminMod_Reason_Required");
            return;
        }

        if (trimmed.Length > MaxReasonLength)
        {
            RejectReasonError = AppResources.GetString("AdminMod_Reason_TooLong");
            return;
        }

        RejectReasonError = string.Empty;
        IsBusyAction = true;
        ClearFeedback();
        try
        {
            await _adminGateway.RejectLandlordAsync(target.Id, new ReasonRequest(trimmed), target.Version);
            PendingLandlords.Remove(target);
            PendingLandlordsCount = Math.Max(0, PendingLandlordsCount - 1);
            CancelReject();

            if (PendingLandlords.Count == 0 && PendingLandlordsCount > 0)
            {
                await LoadLandlordsPageAsync(page: 1, append: false, isRefresh: true);
            }
            else
            {
                HasContent = PendingLandlords.Count > 0;
                State = HasContent ? ViewState.Content : ViewState.Empty;
            }

            SetFeedback(
                string.Format(CultureInfo.CurrentCulture, AppResources.GetString("AdminMod_RejectedSuccess"), target.FullName),
                isError: false);
        }
        catch (ApiException ex)
        {
            SetFeedback(ErrorMessageMapper.Map(ex, null), isError: true);
            if (AdminFormatting.IsConcurrencyOrStateError(ex))
            {
                CancelReject();
                await LoadLandlordsPageAsync(page: 1, append: false, isRefresh: true);
            }
        }
        catch (Exception ex)
        {
            SetFeedback(ErrorMessageMapper.Map(ex, null), isError: true);
        }
        finally
        {
            IsBusyAction = false;
        }
    }

    [RelayCommand]
    private Task SearchUsersAsync()
    {
        if (IsBusyAction)
        {
            return Task.CompletedTask;
        }

        ActiveTab = AdminModerationTab.Users;
        ClearFeedback();
        return LoadUsersPageAsync(page: 1, append: false, isRefresh: false);
    }

    [RelayCommand]
    private Task ClearSearchAsync()
    {
        if (IsBusyAction)
        {
            return Task.CompletedTask;
        }

        SearchText = string.Empty;
        return SearchUsersAsync();
    }

    [RelayCommand]
    private Task FilterRoleAsync(string? role)
    {
        if (IsBusyAction)
        {
            return Task.CompletedTask;
        }

        SelectedRole = string.IsNullOrWhiteSpace(role) || string.Equals(role.Trim(), "All", StringComparison.OrdinalIgnoreCase)
            ? null
            : role.Trim();
        return LoadUsersPageAsync(page: 1, append: false, isRefresh: false);
    }

    [RelayCommand]
    private Task FilterStatusAsync(string? status)
    {
        if (IsBusyAction)
        {
            return Task.CompletedTask;
        }

        SelectedStatus = string.IsNullOrWhiteSpace(status) || string.Equals(status.Trim(), "All", StringComparison.OrdinalIgnoreCase)
            ? null
            : status.Trim();
        return LoadUsersPageAsync(page: 1, append: false, isRefresh: false);
    }

    [RelayCommand]
    private async Task OpenUserDetailAsync(AdminUserListItemModel? item)
    {
        if (item is null || string.IsNullOrWhiteSpace(item.Id))
        {
            return;
        }

        await _navigation.GoToAsync($"{AppRoutes.AdminUser}?userId={Uri.EscapeDataString(item.Id)}");
    }

    protected override void OnLanguageChanged()
    {
        foreach (var landlord in PendingLandlords)
        {
            landlord.RefreshLocalizedText();
        }

        foreach (var user in Users)
        {
            user.RefreshLocalizedText();
        }

        OnPropertyChanged(nameof(LandlordsTabTitle));
        OnPropertyChanged(nameof(UsersTabTitle));
        OnPropertyChanged(nameof(EmptyTitle));
        OnPropertyChanged(nameof(EmptyMessage));
    }

    private Task LoadActiveTabAsync(bool isRefresh) =>
        ActiveTab == AdminModerationTab.Landlords
            ? LoadLandlordsPageAsync(page: 1, append: false, isRefresh: isRefresh)
            : LoadUsersPageAsync(page: 1, append: false, isRefresh: isRefresh);

    private Task LoadLandlordsPageAsync(int page, bool append, bool isRefresh) =>
        RunAsync(async () =>
        {
            var result = await _adminGateway.ListPendingLandlordsAsync(page, DefaultPageSize);
            if (!append)
            {
                PendingLandlords.Clear();
            }

            foreach (var dto in result.Items)
            {
                PendingLandlords.Add(new PendingLandlordItemModel(dto));
            }

            _landlordPage = result.PageNumber;
            PendingLandlordsCount = result.TotalCount;
            CanLoadMoreLandlords = PendingLandlords.Count < result.TotalCount;
            return PendingLandlords.Count > 0;
        }, isRefresh: isRefresh);

    private Task LoadUsersPageAsync(int page, bool append, bool isRefresh) =>
        RunAsync(async () =>
        {
            var result = await _adminGateway.ListAdminUsersAsync(
                search: string.IsNullOrWhiteSpace(SearchText) ? null : SearchText.Trim(),
                role: SelectedRole,
                status: SelectedStatus,
                pageNumber: page,
                pageSize: DefaultPageSize);

            if (!append)
            {
                Users.Clear();
            }

            foreach (var dto in result.Items)
            {
                Users.Add(new AdminUserListItemModel(dto));
            }

            _userPage = result.PageNumber;
            _totalUsersCount = result.TotalCount;
            CanLoadMoreUsers = Users.Count < _totalUsersCount;
            return Users.Count > 0;
        }, isRefresh: isRefresh);

    private void OnSessionChanged(bool sessionEnded)
    {
        if (sessionEnded || !string.Equals(_appSession?.CurrentRole, "Admin", StringComparison.OrdinalIgnoreCase))
        {
            ClearSensitiveData();
        }
    }

    private void ClearSensitiveData()
    {
        PendingLandlords.Clear();
        Users.Clear();
        _landlordPage = 1;
        _userPage = 1;
        _totalUsersCount = 0;
        PendingLandlordsCount = 0;
        CanLoadMoreLandlords = false;
        CanLoadMoreUsers = false;
        SearchText = string.Empty;
        SelectedRole = null;
        SelectedStatus = null;
        CancelReject();
        ClearFeedback();
        HasContent = false;
        State = ViewState.Empty;
    }

    private void SetFeedback(string message, bool isError)
    {
        FeedbackMessage = message;
        IsFeedbackError = isError;
    }

    private void ClearFeedback()
    {
        FeedbackMessage = string.Empty;
        IsFeedbackError = false;
    }
}
