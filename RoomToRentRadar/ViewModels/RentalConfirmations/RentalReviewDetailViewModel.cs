using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Models.RentalConfirmations;
using RoomToRentRadar.Services.RentalConfirmations;

namespace RoomToRentRadar.ViewModels.RentalConfirmations;

public sealed partial class RentalReviewDetailViewModel : RentalScreenViewModel, IQueryAttributable
{
    private readonly IRentalWorkspaceService _service;
    private readonly Func<string, byte[], int, CancellationToken, Task<RentalContractPreview.Page>> _renderContract;
    private (Guid RequestId, int Version, (Guid? UserId, long Epoch) Session, byte[] Content)? _previewDocument;
    private Guid _requestId;
    private int? _notificationVersion;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReview), nameof(CanDecide), nameof(RoomMetadata), nameof(MoveInDateText),
        nameof(StatusText), nameof(SubmittedText), nameof(TenantText), nameof(ContractTypeText), nameof(ContractSizeText),
        nameof(CanPreviewContract), nameof(NoticeText))]
    private RentalReview? _review;
    [ObservableProperty] private string? _reason;
    [ObservableProperty] private string? _decisionError;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasContractPreview))] private ImageSource? _contractImage;
    [ObservableProperty] private string? _previewError;
    [ObservableProperty] private bool _hasPreviousContractPage;
    [ObservableProperty] private bool _hasNextContractPage;
    private int _contractPage;

    public RentalReviewDetailViewModel(IRentalWorkspaceService service, IAuthSessionState session)
        : this(service, session, RentalContractPreview.RenderAsync)
    {
    }

    internal RentalReviewDetailViewModel(IRentalWorkspaceService service, IAuthSessionState session,
        Func<string, byte[], int, CancellationToken, Task<RentalContractPreview.Page>> renderContract) : base(session)
    {
        _service = service;
        _renderContract = renderContract;
    }

    public bool HasReview => Review is not null;
    public bool CanDecide => Review?.RequestStatus == RentalRequestStatus.PendingConfirmation;
    public bool CanPreviewContract => CanDecide && Review?.Contract is not null;
    public bool HasContractPreview => ContractImage is not null;
    public string? NoticeText => RentalVersionNotice.For(_notificationVersion, Review?.SubmissionVersion);
    public string? RoomMetadata
    {
        get
        {
            if (Review is not { Room: var room })
                return null;
            var code = string.Format(Text("Rental_RoomCode"), room.RoomId);
            return string.IsNullOrWhiteSpace(room.UnitLabel)
                ? code
                : $"{code} · {string.Format(Text("Rental_RoomUnit"), room.UnitLabel)}";
        }
    }
    public string? MoveInDateText => Review?.MoveInDate.ToString("d");
    public string? StatusText => Review is { } review ? RentalHistoryItem.StatusText(review.RequestStatus) : null;
    public string? SubmittedText => Review is { } review
        ? string.Format(Text("Rental_ReviewSubmitted"), review.SubmittedAt.ToLocalTime())
        : null;
    public string? TenantText => Review is null ? null : string.IsNullOrWhiteSpace(Review.TenantName)
        ? Text("Rental_ReviewTenantUnavailable") : Review.TenantName;
    public string? ContractTypeText => Review?.Contract?.MediaType switch
    {
        "application/pdf" => "PDF",
        "image/jpeg" => "JPEG",
        "image/png" => "PNG",
        _ => null
    };
    public string? ContractSizeText => Review?.Contract is not { SizeBytes: > 0 } contract ? null
        : contract.SizeBytes >= 1024 * 1024 ? $"{contract.SizeBytes / (1024d * 1024):N1} MiB"
        : $"{contract.SizeBytes / 1024d:N1} KiB";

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
                    return await _service.GetReviewAsync(_requestId, stamp, token);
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
        if (Review is not { RequestStatus: RentalRequestStatus.PendingConfirmation } current || IsLoading || decision is null)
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
                return await _service.DecideAsync(current.RequestId, new(current.SubmissionVersion, decision, reason), stamp, token);
            }
            catch (RentalRequestException error) when (error.StatusCode == System.Net.HttpStatusCode.Conflict)
            {
                stale = true;
                return await _service.GetReviewAsync(current.RequestId, stamp, token);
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
        if (Review is not { RequestStatus: RentalRequestStatus.PendingConfirmation, Contract: { } contract } request || IsLoading)
            return Task.CompletedTask;
        var stamp = ActiveSession;
        PreviewError = null;
        var cached = _previewDocument is { } document && document.RequestId == request.RequestId &&
            document.Version == request.SubmissionVersion && document.Session == stamp
            ? document.Content : null;
        return LoadAsync(async token =>
        {
            try
            {
                var content = cached ?? await _service.GetReviewContractAsync(request.RequestId, request.SubmissionVersion, stamp, token);
                var rendered = await _renderContract(contract.MediaType, content, page, token);
                return (Document: content, Page: rendered);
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
                return (Document: (byte[]?)null, Page: (RentalContractPreview.Page?)null);
            }
        }, rendered =>
        {
            if (rendered.Document is null || rendered.Page is null)
            {
                PreviewError = Text("Rental_ContractPreviewError");
                return;
            }
            _previewDocument = (request.RequestId, request.SubmissionVersion, stamp, rendered.Document);
            _contractPage = page;
            var image = rendered.Page.Image;
            ContractImage = ImageSource.FromStream(() => new MemoryStream(image, writable: false));
            HasPreviousContractPage = page > 0;
            HasNextContractPage = page + 1 < rendered.Page.PageCount;
        });
    }

    private void ClearPreview()
    {
        _previewDocument = null;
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
