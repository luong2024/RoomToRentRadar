using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Localization;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.Models.Deposits;
using RoomToRentRadar.Services.Deposits;

namespace RoomToRentRadar.ViewModels.Deposits;

public sealed record DepositNotificationItem(DepositNotificationDto Notification, string Heading, string CreatedAt);

public sealed partial class DepositNotificationsViewModel(
    IDepositPaymentService payments,
    INavigationService navigation,
    IAuthSessionState session) : DepositScreenViewModelBase(session)
{
    private string? _nextCursor;
    private CancellationTokenSource? _request;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmpty))]
    public partial IReadOnlyList<DepositNotificationItem> Items { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmpty), nameof(CanLoadMore))]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmpty))]
    public partial string? ErrorMessage { get; private set; }

    public bool ShowEmpty => !IsLoading && ErrorMessage is null && Items.Count == 0;
    public bool CanLoadMore => !IsLoading && _nextCursor is not null;

    [RelayCommand]
    public Task RefreshAsync() => LoadAsync(null);

    [RelayCommand]
    public Task LoadMoreAsync() => _nextCursor is { } cursor ? LoadAsync(cursor) : Task.CompletedTask;

    [RelayCommand]
    private async Task GoBackAsync()
    {
        try
        {
            await navigation.GoToAsync("..");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            ErrorMessage = Text("Deposit_Error_NavigationFailed");
        }
    }

    private async Task LoadAsync(string? cursor)
    {
        var stamp = ActiveSession;
        if (!IsActive || !IsCurrentSession(stamp) || _request is not null ||
            !(IsStudentSession || string.Equals(SessionState.CurrentUser?.Role, UserRoleConstants.Landlord,
                StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        using var request = new CancellationTokenSource();
        _request = request;
        IsLoading = true;
        ErrorMessage = null;
        try
        {
            var page = await payments.GetNotificationsAsync(cursor, request.Token);
            if (!ReferenceEquals(_request, request) || !IsCurrentSession(stamp))
            {
                return;
            }

            var previous = cursor is null ? Enumerable.Empty<DepositNotificationItem>() : Items;
            Items = previous.Concat(page.Items.Select(CreateItem))
                .DistinctBy(item => (item.Notification.TransactionId, item.Notification.Status))
                .ToArray();
            _nextCursor = page.NextCursor == cursor ? null : page.NextCursor;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            // The page closed or the authenticated session changed.
        }
        catch (Exception ex)
        {
            if (ReferenceEquals(_request, request) && IsCurrentSession(stamp))
            {
                ErrorMessage = DepositErrorMapper.MapException(ex);
            }
        }
        finally
        {
            if (ReferenceEquals(_request, request))
            {
                _request = null;
                IsLoading = false;
            }
        }
    }

    private static DepositNotificationItem CreateItem(DepositNotificationDto notice)
    {
        var heading = notice.Status switch
        {
            "Succeeded" => Text("Deposit_NotificationsSucceeded"),
            "Expired" => Text("Deposit_NotificationsExpired"),
            "RequiresManualReview" => Text("Deposit_NotificationsReview"),
            _ => Text("Deposit_Status_Unrecognized")
        };
        var timestamp = notice.CreatedAtUtc.ToLocalTime().ToString("g", LocalizationResourceManager.Instance.CurrentCulture);
        return new DepositNotificationItem(notice, heading, timestamp);
    }

    protected override void OnLocalizationUpdated() =>
        Items = Items.Select(item => CreateItem(item.Notification)).ToArray();

    protected override void OnSessionChangedAfterClear() => _ = LoadAsync(null);

    protected override void OnDeactivated() => ClearSessionState();

    protected override void ClearSessionState()
    {
        var request = _request;
        _request = null;
        request?.Cancel();
        _nextCursor = null;
        Items = [];
        ErrorMessage = null;
        IsLoading = false;
        OnPropertyChanged(nameof(CanLoadMore));
    }
}
