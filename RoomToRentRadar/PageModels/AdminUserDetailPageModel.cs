using System.Globalization;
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
/// Admin User Account Detail PageModel (US19 / T19.2, UC-40, UC-45, BR-ADM-01..04, US15).
/// Supports inspecting account details, approving/rejecting pending landlords, and locking/unlocking accounts.
/// </summary>
public sealed partial class AdminUserDetailPageModel : BasePageModel
{
    public const int MaxReasonLength = 500;

    private readonly IAdminGateway _adminGateway;
    private readonly INavigationService _navigation;
    private readonly IDeviceActions _deviceActions;
    private readonly IAppSession? _appSession;

    private string _userId = string.Empty;
    private AdminUserDetailDto? _detail;

    public bool IsOffline => State == ViewState.Offline;

    [ObservableProperty]
    public partial bool IsBusyAction { get; set; }

    [ObservableProperty]
    public partial string FullName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Initials { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Email { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPhoneNumber))]
    public partial string PhoneNumber { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string FormattedPhoneNumber { get; set; } = string.Empty;

    public bool HasPhoneNumber => !string.IsNullOrWhiteSpace(PhoneNumber);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStudentCode))]
    public partial string StudentCode { get; set; } = string.Empty;

    public bool HasStudentCode => !string.IsNullOrWhiteSpace(StudentCode);

    [ObservableProperty]
    public partial string RoleLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StatusLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string AuthProviderLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string CreatedAtText { get; set; } = string.Empty;

    // Landlord Verification Section
    [ObservableProperty]
    public partial bool IsLandlord { get; set; }

    [ObservableProperty]
    public partial bool CanVerifyLandlord { get; set; }

    [ObservableProperty]
    public partial bool IsPendingLandlord { get; set; }

    [ObservableProperty]
    public partial bool IsVerifiedLandlord { get; set; }

    [ObservableProperty]
    public partial bool IsRejectedLandlord { get; set; }

    [ObservableProperty]
    public partial bool IsDangerStatus { get; set; }

    [ObservableProperty]
    public partial string VerificationStatusLabel { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRejectionReason))]
    public partial string LandlordRejectionReason { get; set; } = string.Empty;

    public bool HasRejectionReason => !string.IsNullOrWhiteSpace(LandlordRejectionReason);

    [ObservableProperty]
    public partial bool IsRejectFormVisible { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RejectReasonCounter))]
    public partial string RejectReason { get; set; } = string.Empty;

    public string RejectReasonCounter => $"{(RejectReason?.Trim().Length ?? 0)}/{MaxReasonLength}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRejectReasonError))]
    public partial string RejectReasonError { get; set; } = string.Empty;

    public bool HasRejectReasonError => !string.IsNullOrWhiteSpace(RejectReasonError);

    // Account Lock & Security Section
    [ObservableProperty]
    public partial bool IsLocked { get; set; }

    [ObservableProperty]
    public partial bool IsLockedByAdmin { get; set; }

    [ObservableProperty]
    public partial bool IsAdminAccount { get; set; }

    [ObservableProperty]
    public partial bool CanLockAccount { get; set; }

    [ObservableProperty]
    public partial bool CanUnlockAccount { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAdminLockReason))]
    public partial string AdminLockReason { get; set; } = string.Empty;

    public bool HasAdminLockReason => !string.IsNullOrWhiteSpace(AdminLockReason);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAutoLockoutText))]
    public partial string AutoLockoutText { get; set; } = string.Empty;

    public bool HasAutoLockoutText => !string.IsNullOrWhiteSpace(AutoLockoutText);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LockReasonCounter))]
    public partial string LockReason { get; set; } = string.Empty;

    public string LockReasonCounter => $"{(LockReason?.Trim().Length ?? 0)}/{MaxReasonLength}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLockReasonError))]
    public partial string LockReasonError { get; set; } = string.Empty;

    public bool HasLockReasonError => !string.IsNullOrWhiteSpace(LockReasonError);

    // Feedback Banner
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFeedback))]
    public partial string FeedbackMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsFeedbackError { get; set; }

    public bool HasFeedback => !string.IsNullOrWhiteSpace(FeedbackMessage);

    public AdminUserDetailPageModel(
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
            _ = new WeakAdminSessionSubscription<AdminUserDetailPageModel>(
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

    public Task InitializeAsync(string? userId)
    {
        _userId = userId?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(_userId))
        {
            _detail = null;
            HasContent = false;
            State = ViewState.Empty;
            return Task.CompletedTask;
        }

        return LoadDetailAsync(isRefresh: false);
    }

    [RelayCommand]
    private Task RefreshAsync() =>
        string.IsNullOrWhiteSpace(_userId) ? Task.CompletedTask : LoadDetailAsync(isRefresh: true);

    [RelayCommand]
    private Task BackAsync() => _navigation.GoBackAsync();

    [RelayCommand]
    private async Task CallUserAsync()
    {
        if (string.IsNullOrWhiteSpace(PhoneNumber))
        {
            return;
        }

        await _deviceActions.DialPhoneAsync(PhoneNumber);
    }

    [RelayCommand]
    private async Task ApproveLandlordAsync()
    {
        if (_detail is null || !CanVerifyLandlord || IsBusyAction)
        {
            return;
        }

        IsBusyAction = true;
        ClearFeedback();
        try
        {
            var updated = await _adminGateway.ApproveLandlordAdminAsync(_detail.Id, _detail.Version);
            ApplyDetail(updated);
            IsRejectFormVisible = false;
            SetFeedback(
                string.Format(CultureInfo.CurrentCulture, AppResources.GetString("AdminMod_ApprovedSuccess"), updated.FullName),
                isError: false);
        }
        catch (ApiException ex)
        {
            await HandleMutationApiErrorAsync(ex);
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
    private void ToggleRejectForm()
    {
        IsRejectFormVisible = !IsRejectFormVisible;
        if (!IsRejectFormVisible)
        {
            RejectReason = string.Empty;
            RejectReasonError = string.Empty;
        }
    }

    [RelayCommand]
    private async Task ConfirmRejectLandlordAsync()
    {
        if (_detail is null || !CanVerifyLandlord || IsBusyAction)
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
            var updated = await _adminGateway.RejectLandlordAsync(_detail.Id, new ReasonRequest(trimmed), _detail.Version);
            ApplyDetail(updated);
            IsRejectFormVisible = false;
            RejectReason = string.Empty;
            SetFeedback(
                string.Format(CultureInfo.CurrentCulture, AppResources.GetString("AdminMod_RejectedSuccess"), updated.FullName),
                isError: false);
        }
        catch (ApiException ex)
        {
            await HandleMutationApiErrorAsync(ex);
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
    private async Task LockAccountAsync()
    {
        if (_detail is null || !CanLockAccount || IsBusyAction)
        {
            return;
        }

        var trimmed = LockReason?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            LockReasonError = AppResources.GetString("AdminMod_Reason_Required");
            return;
        }

        if (trimmed.Length > MaxReasonLength)
        {
            LockReasonError = AppResources.GetString("AdminMod_Reason_TooLong");
            return;
        }

        LockReasonError = string.Empty;
        IsBusyAction = true;
        ClearFeedback();
        try
        {
            var updated = await _adminGateway.LockUserAsync(_detail.Id, new ReasonRequest(trimmed), _detail.Version);
            ApplyDetail(updated);
            LockReason = string.Empty;
            SetFeedback(AppResources.GetString("AdminUser_LockedSuccess"), isError: false);
        }
        catch (ApiException ex)
        {
            await HandleMutationApiErrorAsync(ex);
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
    private async Task UnlockAccountAsync()
    {
        if (_detail is null || !CanUnlockAccount || IsBusyAction)
        {
            return;
        }

        IsBusyAction = true;
        ClearFeedback();
        try
        {
            var updated = await _adminGateway.UnlockUserAsync(_detail.Id, _detail.Version);
            ApplyDetail(updated);
            SetFeedback(AppResources.GetString("AdminUser_UnlockedSuccess"), isError: false);
        }
        catch (ApiException ex)
        {
            await HandleMutationApiErrorAsync(ex);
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

    protected override void OnLanguageChanged()
    {
        if (_detail is not null)
        {
            ApplyDetail(_detail);
        }
    }

    private Task LoadDetailAsync(bool isRefresh) =>
        RunAsync(async () =>
        {
            var detail = await _adminGateway.GetAdminUserAsync(_userId);
            ApplyDetail(detail);
            return true;
        }, isRefresh: isRefresh);

    private void ApplyDetail(AdminUserDetailDto detail)
    {
        _detail = detail;
        FullName = detail.FullName;
        Initials = AdminFormatting.GetInitials(detail.FullName);
        Email = detail.Email;
        PhoneNumber = detail.PhoneNumber ?? string.Empty;
        FormattedPhoneNumber = AdminFormatting.FormatPhoneNumber(detail.PhoneNumber);
        StudentCode = detail.StudentCode ?? string.Empty;
        RoleLabel = AdminFormatting.GetRoleLabel(detail.Role);
        StatusLabel = AdminFormatting.GetUserStatusLabel(
            detail.IsLocked,
            detail.Role,
            detail.LandlordVerificationStatus,
            detail.IsVerified);
        AuthProviderLabel = AdminFormatting.GetAuthProviderLabel(detail.AuthProvider);
        CreatedAtText = AdminFormatting.FormatDate(detail.CreatedAtUtc);

        IsLandlord = detail.Role == UserRole.Landlord;
        IsPendingLandlord = IsLandlord
            && (detail.LandlordVerificationStatus == LandlordVerificationStatus.Pending
                || (!detail.IsVerified && detail.LandlordVerificationStatus is null));
        IsVerifiedLandlord = !detail.IsLocked
            && IsLandlord
            && !IsPendingLandlord
            && detail.LandlordVerificationStatus != LandlordVerificationStatus.Rejected;
        IsRejectedLandlord = !detail.IsLocked
            && IsLandlord
            && detail.LandlordVerificationStatus == LandlordVerificationStatus.Rejected;
        IsDangerStatus = detail.IsLocked || IsRejectedLandlord;
        CanVerifyLandlord = IsPendingLandlord;
        VerificationStatusLabel = detail.LandlordVerificationStatus switch
        {
            LandlordVerificationStatus.Approved => AppResources.GetString("AdminMod_Status_Verified"),
            LandlordVerificationStatus.Rejected => AppResources.GetString("AdminMod_Status_Rejected"),
            LandlordVerificationStatus.Pending => AppResources.GetString("AdminMod_Status_Pending"),
            _ => detail.IsVerified
                ? AppResources.GetString("AdminMod_Status_Verified")
                : AppResources.GetString("AdminMod_Status_Pending")
        };
        LandlordRejectionReason = detail.LandlordRejectionReason ?? string.Empty;

        IsLocked = detail.IsLocked;
        IsLockedByAdmin = detail.IsLockedByAdmin;
        IsAdminAccount = detail.Role == UserRole.Admin;
        CanLockAccount = !IsAdminAccount && !detail.IsLockedByAdmin;
        CanUnlockAccount = detail.IsLocked;
        AdminLockReason = detail.AdminLockReason ?? string.Empty;
        AutoLockoutText = detail.LockoutEndUtc.HasValue && detail.LockoutEndUtc.Value > DateTime.UtcNow
            ? string.Format(
                CultureInfo.CurrentCulture,
                AppResources.GetString("AdminUser_Label_AutoLockout"),
                AdminFormatting.FormatDateTime(detail.LockoutEndUtc.Value))
            : string.Empty;
    }

    private async Task HandleMutationApiErrorAsync(ApiException ex)
    {
        SetFeedback(ErrorMessageMapper.Map(ex, null), isError: true);
        if (AdminFormatting.IsConcurrencyOrStateError(ex) && !string.IsNullOrWhiteSpace(_userId))
        {
            await LoadDetailAsync(isRefresh: true);
        }
    }

    private void OnSessionChanged(bool sessionEnded)
    {
        if (sessionEnded || !string.Equals(_appSession?.CurrentRole, "Admin", StringComparison.OrdinalIgnoreCase))
        {
            ClearSensitiveData();
        }
    }

    private void ClearSensitiveData()
    {
        _userId = string.Empty;
        _detail = null;
        FullName = string.Empty;
        Initials = string.Empty;
        Email = string.Empty;
        PhoneNumber = string.Empty;
        FormattedPhoneNumber = string.Empty;
        StudentCode = string.Empty;
        RoleLabel = string.Empty;
        StatusLabel = string.Empty;
        AuthProviderLabel = string.Empty;
        CreatedAtText = string.Empty;
        IsLandlord = false;
        CanVerifyLandlord = false;
        IsPendingLandlord = false;
        IsVerifiedLandlord = false;
        IsRejectedLandlord = false;
        IsDangerStatus = false;
        VerificationStatusLabel = string.Empty;
        LandlordRejectionReason = string.Empty;
        IsRejectFormVisible = false;
        RejectReason = string.Empty;
        RejectReasonError = string.Empty;
        IsLocked = false;
        IsLockedByAdmin = false;
        IsAdminAccount = false;
        CanLockAccount = false;
        CanUnlockAccount = false;
        AdminLockReason = string.Empty;
        AutoLockoutText = string.Empty;
        LockReason = string.Empty;
        LockReasonError = string.Empty;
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
