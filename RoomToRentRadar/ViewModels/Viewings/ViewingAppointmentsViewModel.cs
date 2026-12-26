using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.Models.Viewings;
using RoomToRentRadar.Services.Viewings;
using RoomToRentRadar.Shared.Services;

namespace RoomToRentRadar.ViewModels.Viewings;

public partial class ViewingAppointmentsViewModel : ObservableObject, IQueryAttributable
{
    private const int DefaultPageSize = 20;

    private readonly IViewingAppointmentService _viewingService;
    private readonly IAuthenticationSessionService _sessionService;
    private readonly IErrorHandler _errorHandler;
    private readonly INavigationService? _navigationService;
    private readonly Func<string, string, string, string?, Task<bool>>? _displayAlertAsync;
    private readonly Func<string, string, Task<string?>>? _promptReasonAsync;

    private CancellationTokenSource? _loadCts;
    private CancellationTokenSource? _actionCts;
    private int _isDialogOpen;
    private bool _hasLoadedOnce;
    private Guid? _currentUserId;
    private int _currentPage = 1;
    private int _totalCount;

    public ObservableCollection<ViewingAppointmentItem> Appointments { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanLoadMore))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial bool IsRefreshing { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsActionIdle))]
    public partial bool IsActionBusy { get; set; }

    public bool IsActionIdle => !IsActionBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string ErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SelectedFilterKey { get; set; } = "ALL";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRoomFilter))]
    public partial string? ActiveRoomId { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLandlordMode))]
    [NotifyPropertyChangedFor(nameof(IsTenantMode))]
    [NotifyPropertyChangedFor(nameof(PageTitle))]
    [NotifyPropertyChangedFor(nameof(EmptyStateMessage))]
    public partial string CurrentRole { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsEmpty { get; set; }

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool HasRoomFilter => !string.IsNullOrWhiteSpace(ActiveRoomId);
    public bool IsLandlordMode => string.Equals(CurrentRole, "LANDLORD", StringComparison.OrdinalIgnoreCase);
    public bool IsTenantMode => string.Equals(CurrentRole, "STUDENT", StringComparison.OrdinalIgnoreCase);
    public bool CanLoadMore => !IsBusy && Appointments.Count < _totalCount;

    public string PageTitle => IsLandlordMode ? "Viewing Requests" : "My Viewings";

    public string EmptyStateMessage => IsLandlordMode
        ? (HasRoomFilter ? "No viewing requests for this room yet." : "No viewing requests for your rooms yet.")
        : "You have no room viewing appointments yet.";

    public ViewingAppointmentsViewModel(
        IViewingAppointmentService viewingService,
        IAuthenticationSessionService sessionService,
        IErrorHandler errorHandler,
        Func<string, string, string, string?, Task<bool>>? displayAlertAsync = null,
        Func<string, string, Task<string?>>? promptReasonAsync = null,
        INavigationService? navigationService = null)
    {
        _viewingService = viewingService ?? throw new ArgumentNullException(nameof(viewingService));
        _sessionService = sessionService ?? throw new ArgumentNullException(nameof(sessionService));
        _errorHandler = errorHandler ?? throw new ArgumentNullException(nameof(errorHandler));
        _displayAlertAsync = displayAlertAsync;
        _promptReasonAsync = promptReasonAsync;
        _navigationService = navigationService;

        _currentUserId = _sessionService.CurrentUser?.Id;
        CurrentRole = _sessionService.CurrentUser?.Role ?? string.Empty;
        SubscribeToSessionChanges(_sessionService);
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        var previousRoomId = ActiveRoomId;
        if (query.TryGetValue("roomId", out var roomIdValue) && roomIdValue is string rawRoomId)
        {
            // Shell already URL-decodes query parameters; avoid double-unescaping room IDs containing '%'.
            ActiveRoomId = string.IsNullOrWhiteSpace(rawRoomId) ? null : rawRoomId.Trim();
        }
        else
        {
            ActiveRoomId = null;
        }

        if (_hasLoadedOnce && !string.Equals(previousRoomId, ActiveRoomId, StringComparison.Ordinal))
        {
            _ = LoadAsync();
        }
    }

    private void SubscribeToSessionChanges(IAuthenticationSessionService sessionService)
    {
        var weakVm = new WeakReference<ViewingAppointmentsViewModel>(this);
        EventHandler<AuthUser?>? handler = null;
        handler = (_, user) =>
        {
            if (weakVm.TryGetTarget(out var vm))
            {
                RunOnMainThread(() => vm.ApplySessionChanged(user));
            }
            else
            {
                sessionService.CurrentUserChanged -= handler;
            }
        };
        sessionService.CurrentUserChanged += handler;
    }

    private void ApplySessionChanged(AuthUser? user)
    {
        var newUserId = user?.Id;
        var newRole = user?.Role ?? string.Empty;

        // Token refresh for the same user and role emits CurrentUserChanged; keep active list and requests intact.
        if (newUserId.HasValue &&
            newUserId == _currentUserId &&
            string.Equals(newRole, CurrentRole, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        Interlocked.Exchange(ref _loadCts, null)?.Cancel();
        Interlocked.Exchange(ref _actionCts, null)?.Cancel();
        IsBusy = false;
        IsActionBusy = false;
        _hasLoadedOnce = false;
        _currentUserId = newUserId;
        CurrentRole = newRole;
        ActiveRoomId = null;
        Appointments.Clear();
        _currentPage = 1;
        _totalCount = 0;
        IsEmpty = true;
        OnPropertyChanged(nameof(CanLoadMore));
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        await FetchPageAsync(reset: true, targetPage: 1);
    }

    [RelayCommand]
    public async Task RefreshAsync()
    {
        IsRefreshing = true;
        try
        {
            await FetchPageAsync(reset: true, targetPage: 1);
        }
        finally
        {
            IsRefreshing = false;
        }
    }

    [RelayCommand]
    public async Task LoadMoreAsync()
    {
        if (!CanLoadMore)
        {
            return;
        }

        await FetchPageAsync(reset: false, targetPage: _currentPage + 1);
    }

    [RelayCommand]
    public async Task SelectFilterAsync(string filterKey)
    {
        if (string.IsNullOrWhiteSpace(filterKey))
        {
            return;
        }

        SelectedFilterKey = filterKey.Trim().ToUpperInvariant();
        await FetchPageAsync(reset: true, targetPage: 1);
    }

    [RelayCommand]
    public async Task ClearRoomFilterAsync()
    {
        ActiveRoomId = null;
        await FetchPageAsync(reset: true, targetPage: 1);
    }

    [RelayCommand]
    public async Task OpenRoomDetailAsync(ViewingAppointmentItem? item)
    {
        if (item is null || string.IsNullOrWhiteSpace(item.RoomId) || _navigationService is null)
        {
            return;
        }

        await _navigationService.GoToAsync($"{AppRoutes.RoomDetail}?id={Uri.EscapeDataString(item.RoomId)}");
    }

    [RelayCommand]
    public async Task CancelAppointmentAsync(ViewingAppointmentItem? item)
    {
        if (item is null || IsActionBusy)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _isDialogOpen, 1, 0) != 0)
        {
            return;
        }

        try
        {
            if (!item.CanTenantCancel)
            {
                var reason = DateTimeOffset.UtcNow >= item.ScheduledStartUtc
                    ? "Viewing appointments cannot be cancelled at or after the scheduled time."
                    : "This viewing appointment can no longer be cancelled.";
                ErrorMessage = reason;
                await DisplayAlertAsync("Cannot Cancel Viewing", reason, "OK", null);
                return;
            }

            var confirmed = await DisplayAlertAsync(
                "Cancel Viewing",
                $"Cancel your viewing for '{item.RoomTitle}' on {item.LocalDateText} ({item.LocalTimeRangeText})?",
                "Yes, Cancel",
                "Keep");

            if (!confirmed)
            {
                return;
            }

            await ExecuteItemActionAsync(
                item,
                ct => _viewingService.CancelViewingAsync(item.Id, ct),
                successTitle: "Viewing Cancelled",
                successMessage: "Your viewing appointment has been cancelled.");
        }
        finally
        {
            Volatile.Write(ref _isDialogOpen, 0);
        }
    }

    [RelayCommand]
    public async Task CancelByLandlordAsync(ViewingAppointmentItem? item)
    {
        if (item is null || IsActionBusy || !IsLandlordMode || !item.CanLandlordCancel)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _isDialogOpen, 1, 0) != 0)
        {
            return;
        }

        try
        {
            var reason = await PromptReasonAsync(
                "Cancel Confirmed Viewing",
                "Enter a reason for the tenant (minimum 5 characters):");
            if (reason == "__CANCELLED__")
            {
                return;
            }

            var trimmed = reason?.Trim() ?? string.Empty;
            if (trimmed.Length < 5)
            {
                ErrorMessage = "Cancellation reason must be at least 5 characters.";
                await DisplayAlertAsync("Reason Required", ErrorMessage, "OK", null);
                return;
            }

            await ExecuteItemActionAsync(
                item,
                ct => _viewingService.CancelViewingByLandlordAsync(item.Id, trimmed, ct),
                successTitle: "Viewing Cancelled",
                successMessage: "The confirmed viewing appointment has been cancelled.");
        }
        finally
        {
            Volatile.Write(ref _isDialogOpen, 0);
        }
    }

    [RelayCommand]
    public async Task ConfirmAppointmentAsync(ViewingAppointmentItem? item)
    {
        if (item is null || IsActionBusy || !item.CanLandlordAct)
        {
            return;
        }

        await ExecuteItemActionAsync(
            item,
            ct => _viewingService.ConfirmViewingAsync(item.Id, ct),
            successTitle: "Viewing Confirmed",
            successMessage: $"Confirmed viewing for '{item.RoomTitle}' ({item.LocalDateText} {item.LocalTimeRangeText}).");
    }

    [RelayCommand]
    public async Task DeclineAppointmentAsync(ViewingAppointmentItem? item)
    {
        if (item is null || IsActionBusy || !item.CanLandlordAct)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _isDialogOpen, 1, 0) != 0)
        {
            return;
        }

        try
        {
            var reason = await PromptReasonAsync("Decline Viewing", "Enter an optional reason for the tenant:");
            if (reason == "__CANCELLED__")
            {
                return;
            }

            await ExecuteItemActionAsync(
                item,
                ct => _viewingService.DeclineViewingAsync(item.Id, reason, ct),
                successTitle: "Viewing Declined",
                successMessage: "The viewing request has been declined.");
        }
        finally
        {
            Volatile.Write(ref _isDialogOpen, 0);
        }
    }

    private async Task FetchPageAsync(bool reset, int targetPage)
    {
        if (!_sessionService.IsAuthenticated)
        {
            Appointments.Clear();
            _currentPage = 1;
            _totalCount = 0;
            IsEmpty = true;
            ErrorMessage = "Please sign in to view appointments.";
            OnPropertyChanged(nameof(CanLoadMore));
            return;
        }

        CurrentRole = _sessionService.CurrentUser?.Role ?? string.Empty;
        if (!IsTenantMode && !IsLandlordMode)
        {
            Appointments.Clear();
            _currentPage = 1;
            _totalCount = 0;
            IsEmpty = true;
            ErrorMessage = "Viewing appointments are only available for Student and Landlord accounts.";
            OnPropertyChanged(nameof(CanLoadMore));
            return;
        }

        var currentCts = new CancellationTokenSource();
        Interlocked.Exchange(ref _loadCts, currentCts)?.Cancel();

        var expectedRole = CurrentRole;
        var expectedFilter = SelectedFilterKey;
        var expectedRoomId = ActiveRoomId;
        var statusFilter = ParseStatusFilter(expectedFilter);

        IsBusy = true;
        ErrorMessage = string.Empty;

        try
        {
            var result = IsLandlordMode
                ? (expectedRoomId is null
                    ? await _viewingService.GetLandlordViewingsAsync(statusFilter, targetPage, DefaultPageSize, currentCts.Token)
                    : await _viewingService.GetLandlordViewingsAsync(statusFilter, expectedRoomId, targetPage, DefaultPageSize, currentCts.Token))
                : (expectedRoomId is null
                    ? await _viewingService.GetTenantViewingsAsync(statusFilter, targetPage, DefaultPageSize, currentCts.Token)
                    : await _viewingService.GetTenantViewingsAsync(statusFilter, expectedRoomId, targetPage, DefaultPageSize, currentCts.Token));

            if (!ReferenceEquals(_loadCts, currentCts) ||
                !string.Equals(CurrentRole, expectedRole, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(SelectedFilterKey, expectedFilter, StringComparison.Ordinal) ||
                !string.Equals(ActiveRoomId, expectedRoomId, StringComparison.Ordinal))
            {
                return;
            }

            if (!result.IsSuccess || result.Data is null)
            {
                ErrorMessage = result.ErrorMessage ?? "Unable to load viewing appointments.";
                if (reset)
                {
                    Appointments.Clear();
                    _currentPage = 1;
                    _totalCount = 0;
                }

                IsEmpty = Appointments.Count == 0;
                return;
            }

            if (reset)
            {
                Appointments.Clear();
            }

            foreach (var item in result.Data.Items)
            {
                Appointments.Add(item);
            }

            _currentPage = targetPage;
            _totalCount = result.Data.TotalCount;
            _hasLoadedOnce = true;
            IsEmpty = Appointments.Count == 0;
        }
        catch (OperationCanceledException) when (currentCts.IsCancellationRequested)
        {
            // Superseded by a newer load or filter selection.
        }
        catch (Exception ex)
        {
            if (ReferenceEquals(_loadCts, currentCts))
            {
                _errorHandler.HandleError(ex);
                ErrorMessage = "Unable to load viewing appointments.";
            }
        }
        finally
        {
            if (ReferenceEquals(_loadCts, currentCts))
            {
                _loadCts = null;
                IsBusy = false;
                OnPropertyChanged(nameof(CanLoadMore));
            }

            currentCts.Dispose();
        }
    }

    private async Task ExecuteItemActionAsync(
        ViewingAppointmentItem targetItem,
        Func<CancellationToken, Task<ViewingActionResult>> action,
        string successTitle,
        string successMessage)
    {
        var currentCts = new CancellationTokenSource();
        Interlocked.Exchange(ref _actionCts, currentCts)?.Cancel();

        var expectedRole = CurrentRole;
        IsActionBusy = true;
        ErrorMessage = string.Empty;

        try
        {
            var result = await action(currentCts.Token);

            if (!ReferenceEquals(_actionCts, currentCts) ||
                !string.Equals(CurrentRole, expectedRole, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (!result.IsSuccess || result.Appointment is null)
            {
                var error = result.ErrorMessage ?? "Action could not be completed.";
                ErrorMessage = error;
                await DisplayAlertAsync("Cannot Update Viewing", error, "OK", null);
                return;
            }

            var reloadedAfterFilterRemoval = false;
            var index = Appointments.IndexOf(targetItem);
            if (index >= 0)
            {
                var activeFilter = ParseStatusFilter(SelectedFilterKey);
                if (activeFilter.HasValue && result.Appointment.Status != activeFilter.Value)
                {
                    // Reload page 1 so items from page 2+ that shifted into page 1 are not skipped by offset pagination.
                    reloadedAfterFilterRemoval = true;
                }
                else
                {
                    Appointments[index] = result.Appointment;
                }
            }

            IsEmpty = Appointments.Count == 0;
            OnPropertyChanged(nameof(CanLoadMore));
            await DisplayAlertAsync(successTitle, successMessage, "OK", null);

            if (reloadedAfterFilterRemoval)
            {
                await FetchPageAsync(reset: true, targetPage: 1);
            }
        }
        catch (OperationCanceledException) when (currentCts.IsCancellationRequested)
        {
            // Superseded by a newer action.
        }
        catch (Exception ex)
        {
            if (ReferenceEquals(_actionCts, currentCts))
            {
                _errorHandler.HandleError(ex);
                ErrorMessage = "Unable to update viewing appointment.";
            }
        }
        finally
        {
            if (ReferenceEquals(_actionCts, currentCts))
            {
                _actionCts = null;
                IsActionBusy = false;
            }

            currentCts.Dispose();
        }
    }

    private static ViewingAppointmentStatus? ParseStatusFilter(string filterKey) => filterKey switch
    {
        "PENDING" => ViewingAppointmentStatus.Pending,
        "CONFIRMED" => ViewingAppointmentStatus.Confirmed,
        "DECLINED" => ViewingAppointmentStatus.Declined,
        "CANCELLED" => ViewingAppointmentStatus.Cancelled,
        _ => null
    };

    private static void RunOnMainThread(Action action)
    {
#if ANDROID || IOS || MACCATALYST || WINDOWS
        if (Application.Current is null || MainThread.IsMainThread)
        {
            action();
            return;
        }

        MainThread.BeginInvokeOnMainThread(action);
#else
        action();
#endif
    }

    private async Task<bool> DisplayAlertAsync(string title, string message, string accept, string? cancel)
    {
        if (_displayAlertAsync is not null)
        {
            return await _displayAlertAsync(title, message, accept, cancel);
        }

        return await ShellDialogService.DisplayAlertAsync(title, message, accept, cancel);
    }

    private async Task<string?> PromptReasonAsync(string title, string message)
    {
        if (_promptReasonAsync is not null)
        {
            return await _promptReasonAsync(title, message);
        }

#if ANDROID || IOS || MACCATALYST || WINDOWS
        var page = Shell.Current?.CurrentPage ?? Application.Current?.Windows.FirstOrDefault()?.Page;
        if (page is not null)
        {
            var result = await page.DisplayPromptAsync(
                title,
                message,
                accept: "Submit",
                cancel: "Back",
                placeholder: "e.g., Schedule conflict",
                maxLength: 500);
            return result is null ? "__CANCELLED__" : result;
        }
#endif
        return "__CANCELLED__";
    }
}
