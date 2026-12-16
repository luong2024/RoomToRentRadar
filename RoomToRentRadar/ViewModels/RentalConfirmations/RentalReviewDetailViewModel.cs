using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Models.RentalConfirmations;
using RoomToRentRadar.Services.RentalConfirmations;

namespace RoomToRentRadar.ViewModels.RentalConfirmations;

public sealed partial class RentalReviewDetailViewModel(IRentalWorkspaceService service, IAuthSessionState session)
    : RentalScreenViewModel(session), IQueryAttributable
{
    private Guid _requestId;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReview), nameof(CanDecide), nameof(RoomText), nameof(MoveInDateText), nameof(StatusText))]
    private RentalReview? _review;
    [ObservableProperty] private string? _reason;
    [ObservableProperty] private string? _decisionError;

    public bool HasReview => Review is not null;
    public bool CanDecide => Review?.Status == "pendingConfirmation";
    public string? RoomText => Review is { } review ? $"{review.Room.Title} · {review.Room.UnitLabel ?? review.Room.RoomId}" : null;
    public string? MoveInDateText => Review?.MoveInDate.ToString("d");
    public string? StatusText => Review is { } review ? RentalHistoryItem.StatusText(review.Status) : null;

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (!query.TryGetValue("requestId", out var id))
            return;
        var requestId = Guid.TryParse(id?.ToString(), out var parsed) ? parsed : Guid.Empty;
        if (requestId == _requestId)
            return;
        CancelLoad();
        ClearSessionData();
        _requestId = requestId;
    }

    [RelayCommand]
    private Task RefreshAsync()
    {
        var stamp = ActiveSession;
        return _requestId == Guid.Empty ? Task.CompletedTask :
            LoadAsync(token => service.GetReviewAsync(_requestId, stamp, token), review => Review = review);
    }

    [RelayCommand]
    private async Task DecideAsync(string? decision)
    {
        if (Review is not { Status: "pendingConfirmation" } current || IsLoading || decision is null)
            return;
        var reason = Reason?.Trim();
        if (decision != "confirm" && string.IsNullOrEmpty(reason))
        {
            DecisionError = Text("Rental_DecisionReasonRequired");
            return;
        }

        var stamp = ActiveSession;
        var stale = false;
        DecisionError = null;
        await LoadAsync(async token =>
        {
            try
            {
                return await service.DecideAsync(current.RequestId, new(current.SubmissionVersion, decision, reason), stamp, token);
            }
            catch (RentalRequestException error) when (error.StatusCode == System.Net.HttpStatusCode.Conflict)
            {
                stale = true;
                return await service.GetReviewAsync(current.RequestId, stamp, token);
            }
        }, updated =>
        {
            Review = updated with { TenantName = updated.TenantName ?? current.TenantName };
            if (stale)
                DecisionError = Text("Rental_DecisionConflict");
            else
                Reason = null;
        });
    }

    protected override void ClearSessionData()
    {
        base.ClearSessionData();
        Review = null;
        Reason = null;
        DecisionError = null;
    }
}
