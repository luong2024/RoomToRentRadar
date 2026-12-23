using System.ComponentModel;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Models.RentalConfirmations;
using RoomToRentRadar.Services.RentalConfirmations;
using RoomToRentRadar.Services.RoomDetails;

namespace RoomToRentRadar.ViewModels.RentalConfirmations;

public sealed partial class RentalConfirmationFormViewModel(
    IRentalConfirmationService service, IRentalContractPicker picker, IRoomDetailService rooms, INavigationService navigation,
    IAuthSessionState session, PendingRentalSubmissions pendingSubmissions)
    : RentalScreenViewModel(session), IQueryAttributable, ISubmissionNavigationGuard
{
    internal const string SavedRequestParameter = "rentalResult";
    internal const string ResubmitFromDetailParameter = "resubmitFromDetail";
    private string? _roomId;
    private Guid? _requestId;
    private bool _returnToDetail;
    private CancellationTokenSource? _submissionCancellation;
    private bool _isPicking;
    private RentalSubmission? _attempt;
    private DateTimeOffset? _retryAfter;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanEdit), nameof(CanChangeDraft), nameof(HasRoom), nameof(RoomMetadata))]
    private RentalRoom? _room;
    [ObservableProperty] private string? _roomPhotoUrl;
    [ObservableProperty] private string? _roomPriceText;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanEdit), nameof(CanChangeDraft))] private RentalConfirmation? _request;
    [ObservableProperty] private DateTime? _moveInDate;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(SelectedFileText), nameof(SelectedFileSize), nameof(HasReplacement))]
    private RentalUpload? _upload;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanEdit), nameof(CanChangeDraft))] private bool _isSubmitting;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanEdit), nameof(CanChangeDraft))] private bool _uncertain;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanEdit), nameof(CanChangeDraft))] private bool _needsRequestRefresh;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanEdit), nameof(CanChangeDraft), nameof(HasSavedRequest))]
    private RentalConfirmation? _saved;
    [ObservableProperty] private string? _roomError;
    [ObservableProperty] private string? _dateError;
    [ObservableProperty] private string? _fileError;
    [ObservableProperty] private string? _submissionMessage;

    public DateTime Today => DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).Date;
    public bool CanEdit => !IsLoading && !IsSubmitting && !NeedsRequestRefresh && Saved is null && Room is not null &&
        (Uncertain || _requestId is null || Request?.NeedsMoreInformation == true);
    public bool CanChangeDraft => CanEdit && !Uncertain;
    public bool HasSavedRequest => Saved is not null;
    public bool HasRoom => Room is not null;
    public string? RoomMetadata
    {
        get
        {
            if (Room is not { } room)
                return null;

            var code = string.Format(Text("Rental_RoomCode"), room.RoomId);
            return string.IsNullOrWhiteSpace(room.UnitLabel)
                ? code
                : $"{code} · {string.Format(Text("Rental_RoomUnit"), room.UnitLabel)}";
        }
    }

    public bool HasReplacement => Upload is not null;
    public string SelectedFileText => Upload is { } file
        ? file.FileName
        : Request is null ? Text("Rental_NoFile") : Text("Rental_KeepFile");
    public string? SelectedFileSize => Upload is not { } file ? null
        : file.Data.Length >= 1024 * 1024 ? $"{file.Data.Length / (1024d * 1024):N1} MiB"
        : $"{file.Data.Length / 1024d:N1} KiB";

    partial void OnRequestChanged(RentalConfirmation? value) => OnPropertyChanged(nameof(SelectedFileText));
    partial void OnMoveInDateChanged(DateTime? value) => DateError = null;

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName == nameof(IsLoading))
        {
            OnPropertyChanged(nameof(CanEdit));
            OnPropertyChanged(nameof(CanChangeDraft));
        }
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        var hasRoom = query.TryGetValue("roomId", out var rawRoomId);
        var hasRequest = query.TryGetValue("requestId", out var rawRequestId);
        if (!hasRoom && !hasRequest)
            return;

        var roomId = rawRoomId is string encodedRoomId ? Uri.UnescapeDataString(encodedRoomId) : null;
        Guid? requestId = Guid.TryParse(rawRequestId?.ToString(), out var parsedId) ? parsedId : null;
        if (_roomId != roomId || _requestId != requestId)
        {
            CancelLoad();
            ClearSessionData();
            _roomId = roomId;
            _requestId = requestId;
            _returnToDetail = false;
        }

        if (requestId.HasValue && query.TryGetValue(ResubmitFromDetailParameter, out var origin) &&
            origin is Guid parentRequestId && parentRequestId == requestId.Value)
        {
            _returnToDetail = true;
        }
    }

    [RelayCommand]
    private async Task LoadFormAsync()
    {
        OnPropertyChanged(nameof(Today));
        if (IsCurrentSession(ActiveSession) && pendingSubmissions.TakeResult(_roomId, _requestId) is { } saved)
        {
            Room = saved.Room;
            MoveInDate = saved.MoveInDate.ToDateTime(TimeOnly.MinValue);
            AcceptSaved(saved);
            return;
        }
        if (Room is not null && !NeedsRequestRefresh)
            return;
        if (_requestId is { } id)
        {
            var initializeDate = !NeedsRequestRefresh;
            await LoadAsync(token => service.GetDetailAsync(id, token), request =>
            {
                ApplyRequest(request, initializeDate);
                NeedsRequestRefresh = false;
                RestorePendingSubmission();
            });
        }
        else if (!string.IsNullOrWhiteSpace(_roomId))
        {
            await LoadAsync(token => rooms.GetRoomDetailAsync(_roomId, token), room =>
            {
                if (room is null || string.IsNullOrWhiteSpace(room.Id))
                    LoadError = Text("Rental_NotFound");
                else
                {
                    RoomPhotoUrl = room.ImageUrls.FirstOrDefault(url => !string.IsNullOrWhiteSpace(url));
                    RoomPriceText = string.Format(Text("Room_PriceFormat"), room.Price);
                    Room = new RentalRoom(room.Id, room.Title, room.Address, room.UnitLabel);
                    RestorePendingSubmission();
                }
            });
        }
        else
        {
            LoadError = Text("Rental_NotFound");
        }
    }

    [RelayCommand]
    private async Task ChooseFileAsync(CancellationToken cancellationToken)
    {
        var stamp = ActiveSession;
        if (!CanChangeDraft || _isPicking || !IsCurrentSession(stamp))
            return;
        _isPicking = true;
        try
        {
            var file = await picker.PickAsync(cancellationToken);
            if (IsCurrentSession(stamp) && file is not null)
            {
                Upload = file;
                FileError = null;
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (RentalRequestException exception)
        {
            if (IsCurrentSession(stamp))
                FileError = FileErrorText(exception.Errors?.GetValueOrDefault("contract")?.FirstOrDefault());
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            if (IsCurrentSession(stamp))
                FileError = Text("Rental_FileUnreadable");
        }
        finally
        {
            _isPicking = false;
        }
    }

    [RelayCommand]
    private void RemoveFile()
    {
        if (!CanChangeDraft || _isPicking)
            return;
        Upload = null;
        FileError = null;
    }

    [RelayCommand]
    private async Task SubmitAsync()
    {
        var stamp = ActiveSession;
        if (!IsCurrentSession(stamp))
            return;
        if (!CanEdit || _isPicking)
            return;
        if (_retryAfter > DateTimeOffset.UtcNow)
        {
            SubmissionMessage = Text("Rental_RateLimited");
            return;
        }

        if (!Uncertain)
        {
            DateError = MoveInDate is null ? Text("Rental_DateRequired")
                : MoveInDate.Value.Date > Today ? Text("Rental_DateFuture") : null;
            FileError = _requestId is null && Upload is null ? Text("Rental_FileRequired") : null;
            if (DateError is not null || FileError is not null)
                return;

            var payload = new RentalSubmission(Guid.Empty, _requestId, _requestId is null ? Room!.RoomId : null,
                DateOnly.FromDateTime(MoveInDate!.Value), Request?.SubmissionVersion, Upload, stamp.UserId, stamp.Epoch);
            if (_attempt is null || (_attempt with { Key = Guid.Empty }) != payload)
                _attempt = payload with { Key = Guid.NewGuid() };
        }
        if (_attempt is not { } attempt)
            return;

        using var pending = new CancellationTokenSource();
        _submissionCancellation = pending;
        IsSubmitting = true;
        RoomError = SubmissionMessage = null;
        try
        {
            var result = await service.SubmitAsync(attempt, pending.Token);
            if (!IsCurrentSession(stamp))
                return;
            if (result.RequestId == Guid.Empty || (_requestId.HasValue && _requestId != result.RequestId))
                throw new System.Text.Json.JsonException("Unexpected rental confirmation response.");
            AcceptSaved(result);
        }
        catch (RentalRequestException exception)
        {
            if (IsCurrentSession(stamp))
                await ApplySubmitErrorAsync(exception, pending.Token);
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or OperationCanceledException
            or System.Text.Json.JsonException)
        {
            if (IsCurrentSession(stamp))
                MarkUncertain();
        }
        finally
        {
            _submissionCancellation = null;
            IsSubmitting = false;
        }

        if (Saved is { } confirmed && IsCurrentSession(stamp))
            await OpenSavedAsync(confirmed);
    }

    [RelayCommand]
    private void CancelSubmit() => _submissionCancellation?.Cancel();

    [RelayCommand]
    private Task OpenHistoryAsync() => navigation.GoToAsync(AppRoutes.RentalConfirmationHistory);

    [RelayCommand]
    private Task OpenSavedRequestAsync() => !IsSubmitting && IsCurrentSession(ActiveSession) && Saved is { } saved
        ? OpenSavedAsync(saved)
        : Task.CompletedTask;

    public bool ShouldBlockNavigation(bool isForcedSessionRedirect = false) =>
        !isForcedSessionRedirect && (IsSubmitting || _isPicking);

    public override void Deactivate()
    {
        _submissionCancellation?.Cancel();
        base.Deactivate();
    }

    protected override void ClearSessionData()
    {
        _submissionCancellation?.Cancel();
        Room = null;
        RoomPhotoUrl = null;
        RoomPriceText = null;
        Request = null;
        MoveInDate = null;
        Upload = null;
        _attempt = null;
        Saved = null;
        Uncertain = false;
        NeedsRequestRefresh = false;
        _retryAfter = null;
        RoomError = DateError = FileError = SubmissionMessage = null;
        base.ClearSessionData();
    }

    private async Task ApplySubmitErrorAsync(RentalRequestException exception, CancellationToken cancellationToken)
    {
        if (exception.Code is "stale_version" or "invalid_status" && _requestId.HasValue)
        {
            CompleteAttempt();
            NeedsRequestRefresh = true;
            SubmissionMessage = Text("Rental_RequestChanged");
            await LoadFormAsync();
            return;
        }
        if (exception.Code == "submission_in_progress" || exception.StatusCode == HttpStatusCode.RequestTimeout ||
            (int?)exception.StatusCode >= 500)
        {
            _retryAfter = exception.RetryAfter is { } wait ? DateTimeOffset.UtcNow + wait : null;
            MarkUncertain();
            return;
        }
        if (exception.StatusCode == HttpStatusCode.TooManyRequests)
        {
            _retryAfter = exception.RetryAfter is { } wait ? DateTimeOffset.UtcNow + wait : null;
            SubmissionMessage = Text("Rental_RateLimited");
            return;
        }
        var tooLarge = exception.StatusCode == HttpStatusCode.RequestEntityTooLarge;
        var validationRejected = exception.Code == "validation_failed" && exception.Errors is not null;
        if (tooLarge || validationRejected)
        {
            if (tooLarge)
                FileError = Text("Rental_FileTooLarge");
            if (Uncertain && _attempt is { } attempt)
            {
                var stamp = ActiveSession;
                try
                {
                    var saved = await service.CloseSubmissionAsync(attempt, cancellationToken);
                    if (!IsCurrentSession(stamp))
                        return;
                    if (saved is not null)
                    {
                        AcceptSaved(saved);
                        return;
                    }
                }
                catch (Exception error) when (error is HttpRequestException or IOException or OperationCanceledException
                    or System.Text.Json.JsonException)
                {
                    if (IsCurrentSession(stamp))
                    {
                        if (error is RentalRequestException { RetryAfter: { } delay })
                            _retryAfter = DateTimeOffset.UtcNow + delay;
                        MarkUncertain();
                    }
                    return;
                }
            }
            CompleteAttempt();
        }
        if (exception.Code == "submission_closed")
            CompleteAttempt();
        if (exception.Errors is { } errors)
        {
            if (errors.ContainsKey("roomId"))
                RoomError = Text("Rental_RoomInvalid");
            if (errors.TryGetValue("moveInDate", out var date))
                DateError = Text(date.Contains("future_date") ? "Rental_DateFuture" : "Rental_DateRequired");
            if (errors.TryGetValue("contract", out var file))
                FileError = FileErrorText(file.FirstOrDefault());
        }
        SubmissionMessage = Text(exception.StatusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "Rental_SessionError",
            HttpStatusCode.NotFound => "Rental_NotFound",
            HttpStatusCode.Conflict => "Rental_RequestChanged",
            _ => "Rental_SubmitError"
        });
    }

    private void MarkUncertain()
    {
        if (_attempt is { } attempt)
            pendingSubmissions.Save(_roomId, _requestId, attempt);
        Uncertain = true;
        SubmissionMessage = Text("Rental_UnknownResult");
    }

    private void RestorePendingSubmission()
    {
        if (pendingSubmissions.Find(_roomId, _requestId) is not { } attempt)
            return;

        _attempt = attempt;
        MoveInDate = attempt.MoveInDate.ToDateTime(TimeOnly.MinValue);
        Upload = attempt.Upload;
        Uncertain = true;
        SubmissionMessage = Text("Rental_UnknownResult");
    }

    private void CompleteAttempt()
    {
        if (_attempt is { } attempt)
            pendingSubmissions.Remove(_roomId, _requestId, attempt.Key);
        _attempt = null;
        Uncertain = false;
        _retryAfter = null;
    }

    private void AcceptSaved(RentalConfirmation saved)
    {
        Saved = saved;
        CompleteAttempt();
        Upload = null;
        FileError = null;
        SubmissionMessage = null;
    }

    private void ApplyRequest(RentalConfirmation request, bool initializeDate)
    {
        Room = request.Room;
        Request = request;
        if (initializeDate)
            MoveInDate = request.MoveInDate.ToDateTime(TimeOnly.MinValue);
        if (!request.NeedsMoreInformation)
            SubmissionMessage = Text("Rental_RequestChanged");
    }

    private async Task OpenSavedAsync(RentalConfirmation saved)
    {
        try
        {
            var route = _returnToDetail ? ".." : $"../{AppRoutes.RentalConfirmationDetail}?requestId={saved.RequestId:D}";
            await navigation.GoToAsync(route, new ShellNavigationQueryParameters { [SavedRequestParameter] = saved });
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            SubmissionMessage = Text("Rental_SavedOpenHistory");
        }
    }

    private static string FileErrorText(string? code) => Text(code switch
    {
        "file_too_large" => "Rental_FileTooLarge",
        "unsupported_file_type" => "Rental_FileFormat",
        "required" => "Rental_FileRequired",
        _ => "Rental_FileUnreadable"
    });
}
