using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.Models.RentalConfirmations;
using RoomToRentRadar.Services.RentalConfirmations;

namespace RoomToRentRadar.ViewModels.RentalConfirmations;

public sealed record RentalInboxRow(Guid RequestId, string Title, string Subtitle, bool IsUnread, bool IsReview,
    string? NotificationId, int SubmissionVersion);

public sealed partial class RentalInboxViewModel(
    IRentalWorkspaceService service, INavigationService navigation, IAuthSessionState session) : RentalScreenViewModel(session)
{
    private string? _cursor;
    public ObservableCollection<RentalInboxRow> Items { get; } = [];
    public bool IsLandlord => string.Equals(CurrentRole, UserRoleConstants.Landlord, StringComparison.OrdinalIgnoreCase);
    public string ToggleLabel => Text(IsShowingReviews ? "Notification_Title" : "Rental_ReviewQueue");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToggleLabel))]
    private bool _isShowingReviews;
    [ObservableProperty] private bool _hasMore;
    [ObservableProperty] private int _unreadCount;

    [RelayCommand]
    private Task RefreshAsync() => LoadPageAsync(false);

    [RelayCommand]
    private Task LoadMoreAsync() => HasMore ? LoadPageAsync(true) : Task.CompletedTask;

    [RelayCommand]
    private async Task ToggleAsync()
    {
        if (!IsLandlord || IsLoading)
            return;
        IsShowingReviews = !IsShowingReviews;
        Items.Clear();
        HasMore = false;
        _cursor = null;
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task OpenAsync(RentalInboxRow? row)
    {
        if (row is null || IsLoading || !IsCurrentSession(ActiveSession))
            return;
        var stamp = ActiveSession;
        if (row.IsUnread && row.NotificationId is { } id)
        {
            var marked = false;
            await LoadAsync(async token =>
            {
                await service.MarkReadAsync(id, stamp, token);
                return true;
            }, _ => marked = true);
            if (!marked || !IsCurrentSession(stamp))
                return;
        }

        var route = row.IsReview ? AppRoutes.RentalReviewDetail : AppRoutes.RentalConfirmationDetail;
        var destination = $"{route}?requestId={row.RequestId:D}";
        if (row.NotificationId is not null)
            destination += FormattableString.Invariant($"&notificationVersion={row.SubmissionVersion}");
        await navigation.GoToAsync(destination);
    }

    private Task LoadPageAsync(bool append)
    {
        var stamp = ActiveSession;
        var cursor = append ? _cursor : null;
        if (IsShowingReviews)
            return LoadAsync(token => service.GetReviewsAsync(cursor, stamp, token), page =>
                ApplyRows(page.Items.Select(review => new RentalInboxRow(review.RequestId, review.Room.Title,
                    $"{review.Room.UnitLabel ?? review.Room.RoomId} · {review.MoveInDate:d}", false, true, null, review.SubmissionVersion)),
                    page.NextCursor, append));

        return LoadAsync(async token =>
        {
            var page = await service.GetInboxAsync(cursor, stamp, token);
            var count = await service.GetUnreadCountAsync(stamp, token);
            return (page, count);
        }, result =>
        {
            UnreadCount = result.count.Count;
            ApplyRows(result.page.Items.Select(item =>
            {
                var isReview = item.Kind == "rentalReviewRequested";
                return new RentalInboxRow(item.RequestId, Text(isReview ? "Rental_ReviewNotice" : "Rental_DecisionNotice"),
                    $"{item.CreatedAt.ToLocalTime():g} · {string.Format(Text("Rental_NoticeVersion"), item.SubmissionVersion)}",
                    item.ReadAt is null, isReview, item.Id, item.SubmissionVersion);
            }), result.page.NextCursor, append);
        });
    }

    private void ApplyRows(IEnumerable<RentalInboxRow> rows, string? cursor, bool append)
    {
        if (!append)
            Items.Clear();
        foreach (var row in rows)
            Items.Add(row);
        _cursor = cursor;
        HasMore = cursor is not null;
    }

    protected override void ClearSessionData()
    {
        base.ClearSessionData();
        Items.Clear();
        IsShowingReviews = false;
        HasMore = false;
        UnreadCount = 0;
        _cursor = null;
        OnPropertyChanged(nameof(IsLandlord));
    }
}
