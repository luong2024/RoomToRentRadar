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
    IAuthSessionState session) : RentalScreenViewModel(session), IQueryAttributable, ISubmissionNavigationGuard
{
    internal const string SavedRequestParameter = "rentalResult";
    internal const string ResubmitFromDetailParameter = "resubmitFromDetail";
    private string? _roomId;
    private Guid? _requestId;
    private bool _returnToDetail;
    private CancellationTokenSource? _submissionCancellation;
    private bool _isPicking;
    private RentalSubmission? _attempt;
    private RentalConfirmation? _saved;
    private bool _uncertain;
    private DateTimeOffset? _retryAfter;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanEdit), nameof(CanChangeDraft), nameof(HasRoom))] private RentalRoom? _room;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanEdit), nameof(CanChangeDraft))] private RentalConfirmation? _request;
    [ObservableProperty] private DateTime? _moveInDate;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(SelectedFileText), nameof(HasReplacement))]
    private RentalUpload? _upload;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanEdit), nameof(CanChangeDraft))] private bool _isSubmitting;
    [ObservableProperty] private string? _roomError;
    [ObservableProperty] private string? _dateError;
    [ObservableProperty] private string? _fileError;
    [ObservableProperty] private string? _submissionMessage;

    public DateTime Today => DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).Date;
    public bool CanEdit => !IsLoading && !IsSubmitting && _saved is null && Room is not null &&
        (_requestId is null || Request?.NeedsMoreInformation == true);
    public bool CanChangeDraft => CanEdit && !_uncertain;
    public bool HasRoom => Room is not null;
    public bool HasReplacement => Upload is not null;
    public string SelectedFileText => Upload is { } file
        ? $"{file.FileName} ({file.Data.Length / 1024d:N1} KiB)"
        : Request is null ? Text("Rental_NoFile") : Text("Rental_KeepFile");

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
        if (Room is not null)
            return;
        if (_requestId is { } id)
        {
            await LoadAsync(token => service.GetDetailAsync(id, token), request => ApplyRequest(request, initializeDate: true));
        }
        else if (!string.IsNullOrWhiteSpace(_roomId))
        {
            await LoadAsync(token => rooms.GetRoomDetailAsync(_roomId, token), room =>
            {
                if (room is null || string.IsNullOrWhiteSpace(room.Id))
                    LoadError = Text("Rental_NotFound");
                else
                    Room = new RentalRoom(room.Id, room.Title, room.Address, room.UnitLabel);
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
        if (!CanEdit || _isPicking || _uncertain || !IsCurrentSession(stamp))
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
        if (!CanEdit || _isPicking || _uncertain)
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
        if (_saved is { } saved)
        {
            await OpenSavedAsync(saved);
            return;
        }
        if (!CanEdit || _isPicking)
            return;
        if (_retryAfter > DateTimeOffset.UtcNow)
        {
            SubmissionMessage = Text("Rental_RateLimited");
            return;
        }

        DateError = MoveInDate is null ? Text("Rental_DateRequired")
            : MoveInDate.Value.Date > Today ? Text("Rental_DateFuture") : null;
        FileError = _requestId is null && Upload is null ? Text("Rental_FileRequired") : null;
        if (DateError is not null || FileError is not null)
            return;

        var payload = new RentalSubmission(Guid.Empty, _requestId, _requestId is null ? Room!.RoomId : null,
            DateOnly.FromDateTime(MoveInDate!.Value), Request?.SubmissionVersion, Upload, stamp.UserId, stamp.Epoch);
        if (_attempt is null || (_attempt with { Key = Guid.Empty }) != payload)
        {
            if (_uncertain)
            {
                SubmissionMessage = Text("Rental_ResolveBeforeEditing");
                return;
            }
            _attempt = payload with { Key = Guid.NewGuid() };
        }

        using var pending = new CancellationTokenSource();
        _submissionCancellation = pending;
        IsSubmitting = true;
        RoomError = SubmissionMessage = null;
        try
        {
            var result = await service.SubmitAsync(_attempt, pending.Token);
            if (!IsCurrentSession(stamp))
                return;
            if (result.RequestId == Guid.Empty || (_requestId.HasValue && _requestId != result.RequestId))
                throw new System.Text.Json.JsonException("Unexpected rental confirmation response.");
            _saved = result;
            _uncertain = false;
            _attempt = null;
            Upload = null;
        }
        catch (RentalRequestException exception)
        {
            if (IsCurrentSession(stamp))
                await ApplySubmitErrorAsync(exception);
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

        if (_saved is { } confirmed && IsCurrentSession(stamp))
            await OpenSavedAsync(confirmed);
    }

    [RelayCommand]
    private void CancelSubmit() => _submissionCancellation?.Cancel();

    [RelayCommand]
    private Task OpenHistoryAsync() => navigation.GoToAsync(AppRoutes.RentalConfirmationHistory);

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
        Request = null;
        MoveInDate = null;
        Upload = null;
        _attempt = null;
        _saved = null;
        _uncertain = false;
        _retryAfter = null;
        RoomError = DateError = FileError = SubmissionMessage = null;
        base.ClearSessionData();
    }

    private async Task ApplySubmitErrorAsync(RentalRequestException exception)
    {
        if (exception.Code is "stale_version" or "invalid_status" && _requestId is { } id)
        {
            _attempt = null;
            _uncertain = false;
            SubmissionMessage = Text("Rental_RequestChanged");
            await LoadAsync(token => service.GetDetailAsync(id, token), request => ApplyRequest(request, initializeDate: false));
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
        if (exception.StatusCode == HttpStatusCode.RequestEntityTooLarge)
            FileError = Text("Rental_FileTooLarge");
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
        _uncertain = true;
        OnPropertyChanged(nameof(CanChangeDraft));
        SubmissionMessage = Text("Rental_UnknownResult");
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
