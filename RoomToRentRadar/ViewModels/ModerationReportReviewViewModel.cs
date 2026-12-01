using System.Collections.ObjectModel;
using System.Runtime.ExceptionServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Constants;
using RoomToRentRadar.Models;
using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Services.Auth;
using RoomToRentRadar.Services.ErrorHandling;
using RoomToRentRadar.Services.Interactions;
using RoomToRentRadar.Services.Navigation;
using RoomToRentRadar.Shared.Listings;
using RoomToRentRadar.Shared.Moderation;
using RoomToRentRadar.Shared.Reports;

namespace RoomToRentRadar.ViewModels;

public partial class ModerationReportReviewViewModel : ObservableObject, IQueryAttributable
{
    private const int ReportDetailConcurrency = 4;

    private readonly IModerationReportClient _client;
    private readonly AuthService _authService;
    private readonly IProfileClient _profileClient;
    private readonly INavigationService _navigationService;
    private readonly IAlertPrompt _alertPrompt;
    private readonly IErrorHandler _errorHandler;

    private ModerationReportGroupItem? _group;
    private Guid? _currentUserId;
    private bool _isAdmin;
    private ModerationResolutionAction? _pendingAction;
    private IReadOnlyList<Guid> _activeReportIds = [];

    public ObservableCollection<ModerationReportItem> Reports { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInitialLoading))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInitialLoading))]
    [NotifyPropertyChangedFor(nameof(IsContentVisible))]
    public partial bool IsReady { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInitialLoading))]
    [NotifyPropertyChangedFor(nameof(IsContentVisible))]
    public partial bool HasBlockingError { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    public partial string Message { get; set; }

    [ObservableProperty]
    public partial string Title { get; set; }

    [ObservableProperty]
    public partial string ListingStatusText { get; set; }

    [ObservableProperty]
    public partial bool IsListingPublished { get; set; }

    [ObservableProperty]
    public partial bool IsListingHiddenOrRemoved { get; set; }

    [ObservableProperty]
    public partial string SummaryText { get; set; }

    [ObservableProperty]
    public partial string OldestReportText { get; set; }

    [ObservableProperty]
    public partial string ClaimStateText { get; set; }

    [ObservableProperty]
    public partial bool CanClaim { get; set; }

    [ObservableProperty]
    public partial bool CanRelease { get; set; }

    [ObservableProperty]
    public partial bool CanResolve { get; set; }

    [ObservableProperty]
    public partial bool IsActionPanelVisible { get; set; }

    [ObservableProperty]
    public partial string PendingActionTitle { get; set; }

    [ObservableProperty]
    public partial string ResolutionNote { get; set; }

    [ObservableProperty]
    public partial string NoteLengthText { get; set; }

    public ModerationReportReviewViewModel(
        IModerationReportClient client,
        AuthService authService,
        IProfileClient profileClient,
        INavigationService navigationService,
        IAlertPrompt alertPrompt,
        IErrorHandler errorHandler)
    {
        _client = client;
        _authService = authService;
        _profileClient = profileClient;
        _navigationService = navigationService;
        _alertPrompt = alertPrompt;
        _errorHandler = errorHandler;
        Message = string.Empty;
        Title = string.Empty;
        ListingStatusText = string.Empty;
        SummaryText = string.Empty;
        OldestReportText = string.Empty;
        ClaimStateText = string.Empty;
        PendingActionTitle = string.Empty;
        ResolutionNote = string.Empty;
        NoteLengthText = string.Empty;
    }

    public bool HasMessage => !string.IsNullOrEmpty(Message);

    public bool IsInitialLoading => IsBusy && !IsReady && !HasBlockingError;

    public bool IsContentVisible => IsReady && !HasBlockingError;

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        _group = query.TryGetValue(AppRoutes.ModerationReportGroupParameter, out var value)
            && value is ModerationReportGroupItem group
            ? group
            : null;
    }

    [RelayCommand]
    private Task GoBackAsync() => _navigationService.GoBackAsync();

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        var group = _group;
        if (group is null)
        {
            HasBlockingError = true;
            Message = "Không tìm thấy nhóm báo cáo cần xem.";
            return;
        }

        IsBusy = true;
        Message = string.Empty;
        HasBlockingError = false;
        try
        {
            var role = await _authService.GetCurrentRoleAsync(cancellationToken);
            if (role is null)
            {
                HasBlockingError = true;
                Message = "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.";
                return;
            }

            if (role is not (AppUserRole.Moderator or AppUserRole.Admin))
            {
                HasBlockingError = true;
                Message = "Tài khoản của bạn không có quyền kiểm duyệt báo cáo.";
                return;
            }

            _isAdmin = role == AppUserRole.Admin;
            await LoadCurrentUserIdAsync(cancellationToken);
            await ReloadReportsAsync(group, cancellationToken);
            IsReady = true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (ApiException ex)
        {
            ApplyFailure(ModerationReportFailureText.ForLoad(ex.StatusCode), ex);
        }
        catch (Exception ex)
        {
            HasBlockingError = true;
            Message = "Không thể tải chi tiết nhóm báo cáo. Kiểm tra kết nối và thử lại.";
            _errorHandler.HandleError(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task ClaimAsync(CancellationToken cancellationToken)
    {
        if (!CanClaim || IsBusy || RepresentativeActiveReportId is not { } reportId)
        {
            return Task.CompletedTask;
        }

        return RunActionAsync(
            token => _client.ClaimReportAsync(reportId, token),
            "Không thể nhận xử lý nhóm báo cáo. Kiểm tra kết nối và thử lại.",
            async token =>
            {
                Message = "Bạn đã nhận xử lý nhóm báo cáo này.";
                await TryReloadReportsAsync(token);
            },
            cancellationToken);
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task ReleaseAsync(CancellationToken cancellationToken)
    {
        if (!CanRelease || IsBusy || RepresentativeActiveReportId is not { } reportId)
        {
            return;
        }

        var confirmed = await _alertPrompt.ConfirmAsync(
            "Hủy nhận xử lý",
            "Hủy nhận xử lý nhóm báo cáo này để điều hành viên khác tiếp nhận?",
            "Hủy nhận",
            "Giữ lại",
            cancellationToken);
        if (!confirmed)
        {
            return;
        }

        await RunActionAsync(
            token => _client.ReleaseReportAsync(reportId, token),
            "Không thể hủy nhận xử lý nhóm báo cáo. Kiểm tra kết nối và thử lại.",
            async token =>
            {
                Message = "Đã hủy nhận xử lý nhóm báo cáo.";
                await TryReloadReportsAsync(token);
            },
            cancellationToken);
    }

    [RelayCommand]
    private void BeginDismiss()
        => BeginResolve(ModerationResolutionAction.Dismiss);

    [RelayCommand]
    private void BeginHideListing()
        => BeginResolve(ModerationResolutionAction.HideListing);

    [RelayCommand]
    private void BeginRemoveListing()
        => BeginResolve(ModerationResolutionAction.RemoveListing);

    [RelayCommand]
    private void BeginWarnOwner()
        => BeginResolve(ModerationResolutionAction.WarnOwner);

    [RelayCommand]
    private void CancelResolve()
    {
        _pendingAction = null;
        IsActionPanelVisible = false;
        ResolutionNote = string.Empty;
        Message = string.Empty;
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task SubmitResolveAsync(CancellationToken cancellationToken)
    {
        if (_pendingAction is not { } action || IsBusy)
        {
            return;
        }

        if (RepresentativeActiveReportId is not { } reportId)
        {
            Message = "Nhóm báo cáo không còn báo cáo nào đang chờ xử lý.";
            return;
        }

        var note = ResolutionNote?.Trim() ?? string.Empty;
        if (note.Length == 0)
        {
            Message = "Vui lòng nhập ghi chú xử lý.";
            return;
        }

        if (note.Length > ModerationReportLimits.MaximumNoteLength)
        {
            Message = $"Ghi chú xử lý tối đa {ModerationReportLimits.MaximumNoteLength} ký tự.";
            return;
        }

        var confirmed = await _alertPrompt.ConfirmAsync(
            "Xác nhận xử lý",
            $"Áp dụng “{PendingActionTitle}” cho toàn bộ báo cáo đang mở của tin này?",
            "Xử lý",
            "Hủy",
            cancellationToken);
        if (!confirmed)
        {
            return;
        }

        await RunActionAsync(
            token => _client.ResolveReportAsync(reportId, action, note, token),
            "Không thể xử lý nhóm báo cáo. Kiểm tra kết nối và thử lại.",
            async token =>
            {
                _pendingAction = null;
                IsActionPanelVisible = false;
                ResolutionNote = string.Empty;
                await _alertPrompt.ShowAsync(
                    "Đã xử lý",
                    $"Đã áp dụng “{ModerationReportText.ForResolutionAction(action)}” và hoàn tất nhóm báo cáo.",
                    "OK",
                    token);
                await _navigationService.GoBackAsync();
            },
            cancellationToken);
    }

    partial void OnResolutionNoteChanged(string value)
        => NoteLengthText = $"{value?.Length ?? 0}/{ModerationReportLimits.MaximumNoteLength}";

    private Guid? RepresentativeActiveReportId
        => _activeReportIds.Count > 0 ? _activeReportIds[0] : null;

    private async Task RunActionAsync(
        Func<CancellationToken, Task> action,
        string fallbackFailureMessage,
        Func<CancellationToken, Task> onSuccess,
        CancellationToken cancellationToken)
    {
        IsBusy = true;
        Message = string.Empty;
        try
        {
            try
            {
                await action(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (ApiException ex)
            {
                ApplyFailure(ModerationReportFailureText.ForAction(ex.Code, ex.StatusCode), ex);
                await TryReloadReportsAsync(cancellationToken);
                return;
            }
            catch (Exception ex)
            {
                Message = fallbackFailureMessage;
                _errorHandler.HandleError(ex);
                return;
            }

            // The action already succeeded; a failing prompt or navigation must not be
            // reported as an action failure.
            try
            {
                await onSuccess(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                _errorHandler.HandleError(ex);
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ApplyFailure(ModerationReportFailure failure, ApiException exception)
    {
        if (failure.IsBlocking)
        {
            HasBlockingError = true;
        }

        Message = failure.Text;
        if (failure.ShouldLog)
        {
            _errorHandler.HandleError(exception);
        }
    }

    private async Task LoadCurrentUserIdAsync(CancellationToken cancellationToken)
    {
        try
        {
            var profile = await _profileClient.GetProfileAsync(cancellationToken);
            _currentUserId = profile.UserId;
            return;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            // Claim ownership display is best effort; the API still enforces permissions.
        }

        _currentUserId = await _authService.GetCurrentUserIdAsync(cancellationToken);
    }

    private async Task ReloadReportsAsync(
        ModerationReportGroupItem group,
        CancellationToken cancellationToken)
    {
        var failures = new List<Exception>();
        var details = await LoadReportDetailsAsync(group, failures, cancellationToken);
        if (details.Length == 0)
        {
            ExceptionDispatchInfo.Capture(failures[0]).Throw();
        }

        Reports.Clear();
        foreach (var detail in details.OrderBy(report => report.CreatedAt))
        {
            Reports.Add(new ModerationReportItem(detail));
        }

        var latest = details[0];
        Title = latest.ListingTitle;
        var listingStatus = latest.ListingStatus;
        ListingStatusText = ModerationReportText.ForListingStatus(listingStatus);
        IsListingPublished = listingStatus == ListingStatus.Published;
        IsListingHiddenOrRemoved = listingStatus is ListingStatus.Hidden or ListingStatus.Removed;
        OldestReportText = group.OldestReportText;
        _activeReportIds = details
            .Where(detail => detail.Status is ListingReportStatus.Open or ListingReportStatus.InReview)
            .Select(detail => detail.Id)
            .ToArray();
        SummaryText = _activeReportIds.Count == 0
            ? "Không còn báo cáo nào đang chờ xử lý"
            : $"{_activeReportIds.Count} báo cáo đang chờ xử lý";
        if (failures.Count > 0)
        {
            Message = $"{failures.Count}/{group.ReportIds.Count} báo cáo không tải được chi tiết. Thử tải lại để xem đầy đủ.";
        }

        UpdateClaimState();
    }

    private async Task<ModerationReportDetailDto[]> LoadReportDetailsAsync(
        ModerationReportGroupItem group,
        List<Exception> failures,
        CancellationToken cancellationToken)
    {
        using var throttle = new SemaphoreSlim(ReportDetailConcurrency, ReportDetailConcurrency);
        var tasks = group.ReportIds.Select(async id =>
        {
            await throttle.WaitAsync(cancellationToken);
            try
            {
                var detail = await _client.GetReportAsync(id, cancellationToken);
                return (Detail: (ModerationReportDetailDto?)detail, Failure: (Exception?)null);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                return (Detail: (ModerationReportDetailDto?)null, Failure: ex);
            }
            finally
            {
                throttle.Release();
            }
        }).ToArray();

        var results = await Task.WhenAll(tasks);
        failures.AddRange(results
            .Where(result => result.Failure is not null)
            .Select(result => result.Failure!));
        return results
            .Where(result => result.Detail is not null)
            .Select(result => result.Detail!)
            .ToArray();
    }

    private async Task TryReloadReportsAsync(CancellationToken cancellationToken)
    {
        if (_group is null || HasBlockingError)
        {
            return;
        }

        try
        {
            await ReloadReportsAsync(_group, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            // Keep the current dashboard; the message already describes the failure.
        }
    }

    private void UpdateClaimState()
    {
        var now = DateTime.UtcNow;
        var activeOwners = Reports
            .Where(report => report.IsActive)
            .Where(report => report.ClaimedByUserId is not null
                && report.ClaimedUntilUtc is { } until
                && until > now)
            .Select(report => report.ClaimedByUserId!.Value)
            .Distinct()
            .ToArray();

        var hasActiveClaim = activeOwners.Length > 0;
        var claimIsMine = hasActiveClaim
            && _currentUserId is { } currentUserId
            && activeOwners.All(owner => owner == currentUserId);

        ClaimStateText = _activeReportIds.Count == 0
            ? "Nhóm báo cáo đã được xử lý xong."
            : !hasActiveClaim
                ? "Chưa có ai nhận xử lý nhóm báo cáo này."
                : claimIsMine
                    ? "Bạn đang xử lý nhóm báo cáo này."
                    : "Điều hành viên khác đang xử lý nhóm báo cáo này.";
        CanClaim = _activeReportIds.Count > 0 && !hasActiveClaim;
        CanRelease = hasActiveClaim && (claimIsMine || _isAdmin);
        CanResolve = _activeReportIds.Count > 0 && (claimIsMine || _isAdmin);
    }

    private void BeginResolve(ModerationResolutionAction action)
    {
        if (!CanResolve || IsBusy)
        {
            return;
        }

        _pendingAction = action;
        PendingActionTitle = ModerationReportText.ForResolutionAction(action);
        ResolutionNote = string.Empty;
        NoteLengthText = $"0/{ModerationReportLimits.MaximumNoteLength}";
        Message = string.Empty;
        IsActionPanelVisible = true;
    }
}
