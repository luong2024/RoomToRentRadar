using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Models.RentalConfirmations;
using RoomToRentRadar.Services.RentalConfirmations;

namespace RoomToRentRadar.ViewModels.RentalConfirmations;

public sealed record RentalHistoryItem(Guid RequestId, string RoomTitle, string RoomId, string Dates, string Status)
{
    public static RentalHistoryItem From(RentalConfirmation request) => new(request.RequestId, request.Room.Title,
        request.Room.RoomId, string.Format(RentalScreenViewModel.Text("Rental_HistoryDates"),
            request.MoveInDate.ToString("d"), request.SubmittedAt.ToLocalTime().ToString("g")),
        StatusText(request.RequestStatus));

    internal static string StatusText(RentalRequestStatus status) => RentalScreenViewModel.Text(status switch
    {
        RentalRequestStatus.PendingConfirmation => "Rental_StatusPending",
        RentalRequestStatus.AwaitingAssignment => "Rental_StatusAwaitingAssignment",
        RentalRequestStatus.NeedsMoreInformation => "Rental_StatusNeedsInfo",
        RentalRequestStatus.Confirmed => "Rental_StatusConfirmed",
        RentalRequestStatus.Rejected => "Rental_StatusRejected",
        _ => "Rental_StatusUnknown"
    });
}

public sealed partial class RentalConfirmationHistoryViewModel(
    IRentalConfirmationService service, INavigationService navigation, IAuthSessionState session,
    PendingRentalSubmissions pendingSubmissions)
    : RentalScreenViewModel(session)
{
    private string? _cursor;
    private bool _retryNextPage;
    private bool _loaded;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsEmpty))] private ObservableCollection<RentalHistoryItem> _items = [];
    [ObservableProperty] private bool _hasMore;
    public bool IsEmpty => _loaded && !IsLoading && LoadError is null && Items.Count == 0;

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(IsLoading) or nameof(LoadError))
            OnPropertyChanged(nameof(IsEmpty));
    }

    [RelayCommand]
    private Task RefreshAsync()
    {
        if (IsLoading)
            return Task.CompletedTask;
        _retryNextPage = false;
        return LoadAsync(async token =>
        {
            var page = await service.GetHistoryAsync(null, token);
            await pendingSubmissions.ReconcileAsync(service, token);
            return page;
        }, page => ApplyPage(page, append: false));
    }

    [RelayCommand]
    private Task LoadMoreAsync()
    {
        if (IsLoading || _cursor is null)
            return Task.CompletedTask;
        var cursor = _cursor;
        _retryNextPage = true;
        return LoadAsync(token => service.GetHistoryAsync(cursor, token), page => ApplyPage(page, append: true));
    }

    [RelayCommand]
    private Task RetryAsync() => _retryNextPage ? LoadMoreAsync() : RefreshAsync();

    [RelayCommand]
    private Task OpenAsync(RentalHistoryItem? item) => item is null ? Task.CompletedTask :
        navigation.GoToAsync($"{AppRoutes.RentalConfirmationDetail}?requestId={item.RequestId:D}");

    protected override void ClearSessionData()
    {
        _loaded = false;
        _retryNextPage = false;
        _cursor = null;
        Items = [];
        HasMore = false;
        base.ClearSessionData();
    }

    private void ApplyPage(RentalConfirmationPage page, bool append)
    {
        _loaded = true;
        var rows = page.Items.Select(RentalHistoryItem.From);
        if (append)
        {
            var existing = Items.Select(item => item.RequestId).ToHashSet();
            foreach (var row in rows)
                if (existing.Add(row.RequestId))
                    Items.Add(row);
        }
        else
        {
            Items = new ObservableCollection<RentalHistoryItem>(rows);
        }
        _cursor = page.NextCursor;
        HasMore = !string.IsNullOrEmpty(_cursor);
    }
}
