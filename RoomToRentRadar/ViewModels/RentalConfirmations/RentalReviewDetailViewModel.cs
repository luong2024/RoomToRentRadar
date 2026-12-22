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
    private int? _notificationVersion;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReview), nameof(CanDecide), nameof(RoomText), nameof(MoveInDateText), nameof(StatusText),
        nameof(CanPreviewContract), nameof(NoticeText))]
    private RentalReview? _review;
    [ObservableProperty] private string? _reason;
    [ObservableProperty] private string? _decisionError;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasContractPreview))] private ImageSource? _contractImage;
    [ObservableProperty] private string? _previewError;
    [ObservableProperty] private bool _hasPreviousContractPage;
    [ObservableProperty] private bool _hasNextContractPage;
    private int _contractPage;

    public bool HasReview => Review is not null;
    public bool CanDecide => Review?.Status == "pendingConfirmation";
    public bool CanPreviewContract => CanDecide && Review?.Contract is not null;
    public bool HasContractPreview => ContractImage is not null;
    public string? NoticeText => RentalVersionNotice.For(_notificationVersion, Review?.SubmissionVersion);
    public string? RoomText => Review is { } review ? $"{review.Room.Title} · {review.Room.UnitLabel ?? review.Room.RoomId}" : null;
    public string? MoveInDateText => Review?.MoveInDate.ToString("d");
    public string? StatusText => Review is { } review ? RentalHistoryItem.StatusText(review.Status) : null;

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (!query.TryGetValue("requestId", out var id))
            return;
        _notificationVersion = RentalVersionNotice.Parse(query);
        OnPropertyChanged(nameof(NoticeText));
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
        ClearPreview();
        var stamp = ActiveSession;
        return _requestId == Guid.Empty ? Task.CompletedTask :
            LoadAsync(async token =>
            {
                try
                {
                    return await service.GetReviewAsync(_requestId, stamp, token);
                }
                catch (RentalRequestException error) when (error.StatusCode == System.Net.HttpStatusCode.NotFound)
                {
                    return null;
                }
            }, review =>
            {
                Review = review;
                if (review is null)
                    LoadError = Text("Rental_NotFound");
            });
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
        ClearPreview();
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

    [RelayCommand]
    private Task OpenContractAsync() => LoadPreviewAsync(0);

    [RelayCommand]
    private Task PreviousContractPageAsync() => HasPreviousContractPage ? LoadPreviewAsync(_contractPage - 1) : Task.CompletedTask;

    [RelayCommand]
    private Task NextContractPageAsync() => HasNextContractPage ? LoadPreviewAsync(_contractPage + 1) : Task.CompletedTask;

    [RelayCommand]
    private void CloseContract()
    {
        CancelLoad();
        ClearPreview();
    }

    private Task LoadPreviewAsync(int page)
    {
        if (Review is not { Status: "pendingConfirmation", Contract: { } contract } request || IsLoading)
            return Task.CompletedTask;
        var stamp = ActiveSession;
        ClearPreview();
        return LoadAsync(async token =>
        {
            try
            {
                var content = await service.GetReviewContractAsync(request.RequestId, request.SubmissionVersion, stamp, token);
                return await RentalContractPreview.RenderAsync(contract.MediaType, content, page, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception error) when (error is HttpRequestException or IOException or InvalidDataException or
                NotSupportedException or ArgumentException or System.Runtime.InteropServices.COMException or OperationCanceledException
#if ANDROID
                or Java.Lang.RuntimeException
#endif
                )
            {
                // Preview failures can originate in the network or in a platform PDF renderer.
                return null;
            }
        }, rendered =>
        {
            if (rendered is null)
            {
                PreviewError = Text("Rental_ContractPreviewError");
                return;
            }
            _contractPage = page;
            ContractImage = ImageSource.FromStream(() => new MemoryStream(rendered.Image, writable: false));
            HasPreviousContractPage = page > 0;
            HasNextContractPage = page + 1 < rendered.PageCount;
        });
    }

    private void ClearPreview()
    {
        ContractImage = null;
        PreviewError = null;
        HasPreviousContractPage = false;
        HasNextContractPage = false;
    }

    public override void Deactivate()
    {
        base.Deactivate();
        ClearPreview();
    }

    protected override void ClearSessionData()
    {
        base.ClearSessionData();
        Review = null;
        Reason = null;
        DecisionError = null;
        ClearPreview();
    }
}
