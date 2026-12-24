using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Models.RentalConfirmations;
using RoomToRentRadar.Services.RentalConfirmations;

namespace RoomToRentRadar.ViewModels.RentalConfirmations;

public sealed partial class RentalConfirmationDetailViewModel(
    IRentalConfirmationService service, INavigationService navigation, IAuthSessionState session)
    : RentalScreenViewModel(session), IQueryAttributable
{
    private Guid _requestId;
    private (RentalConfirmation Request, (Guid? UserId, long Epoch) Session)? _navigationResult;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRequest), nameof(CanResubmit), nameof(StatusText), nameof(StatusHelpText),
        nameof(HasStatusHelp), nameof(ReasonText),
        nameof(MoveInDateText), nameof(SubmittedAtText), nameof(DecisionAtText), nameof(HasReason), nameof(HasDecision), nameof(NoticeText))]
    private RentalConfirmation? _request;
    private int? _notificationVersion;
    public string? NoticeText => RentalVersionNotice.For(_notificationVersion, Request?.SubmissionVersion);

    public bool HasRequest => Request is not null;
    public bool CanResubmit => Request?.NeedsMoreInformation == true;
    public string? StatusText => Request is { } request ? RentalHistoryItem.StatusText(request.RequestStatus) : null;
    public string? StatusHelpText => Request?.RequestStatus switch
    {
        RentalRequestStatus.AwaitingAssignment => Text("Rental_AwaitingAssignmentHelp"),
        RentalRequestStatus.PendingConfirmation => Text("Rental_PendingConfirmationHelp"),
        _ => null
    };
    public bool HasStatusHelp => StatusHelpText is not null;
    public string? ReasonText => Request switch
    {
        { RequestStatus: RentalRequestStatus.NeedsMoreInformation or RentalRequestStatus.Rejected, DecisionReason: { } reason }
            when !string.IsNullOrWhiteSpace(reason) => reason,
        { RequestStatus: RentalRequestStatus.NeedsMoreInformation, NeedsMoreInformationReason: { } reason }
            when !string.IsNullOrWhiteSpace(reason) => reason,
        { RequestStatus: RentalRequestStatus.NeedsMoreInformation } => Text("Rental_ReasonUnavailable"),
        _ => null
    };
    public bool HasReason => ReasonText is not null;
    public bool HasDecision => Request?.DecisionAt is not null;
    public string? DecisionAtText => Request?.DecisionAt?.ToLocalTime().ToString("g");
    public string? MoveInDateText => Request?.MoveInDate.ToString("d");
    public string? SubmittedAtText => Request?.SubmittedAt.ToLocalTime().ToString("g");

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        CancelLoad();
        if (query.ContainsKey("requestId"))
        {
            _notificationVersion = RentalVersionNotice.Parse(query);
            OnPropertyChanged(nameof(NoticeText));
        }
        if (query.TryGetValue("requestId", out var id))
        {
            var requestedId = Guid.TryParse(id?.ToString(), out var parsed) ? parsed : Guid.Empty;
            if (requestedId != _requestId)
            {
                _requestId = requestedId;
                _navigationResult = null;
                Request = null;
            }
        }
        if (query.TryGetValue(RentalConfirmationFormViewModel.SavedRequestParameter, out var result) &&
            result is RentalConfirmation saved && saved.RequestId == _requestId)
        {
            _navigationResult = (saved, SessionStamp);
        }
    }

    [RelayCommand]
    private Task RefreshAsync()
    {
        if (_navigationResult is { } result)
        {
            _navigationResult = null;
            if (IsCurrentSession(result.Session))
            {
                Request = result.Request;
                LoadError = null;
                return Task.CompletedTask;
            }
        }
        if (_requestId != Guid.Empty)
            return LoadAsync(token => service.GetDetailAsync(_requestId, token), request => Request = request);
        LoadError = Text("Rental_NotFound");
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task OpenResubmitAsync() => CanResubmit && !IsLoading
        ? navigation.GoToAsync($"{AppRoutes.RentalConfirmationForm}?requestId={_requestId:D}",
            new ShellNavigationQueryParameters { [RentalConfirmationFormViewModel.ResubmitFromDetailParameter] = _requestId })
        : Task.CompletedTask;

    [RelayCommand]
    private Task OpenHistoryAsync() => navigation.GoToAsync(AppRoutes.RentalConfirmationHistory);

    protected override void ClearSessionData()
    {
        Request = null;
        base.ClearSessionData();
    }
}
