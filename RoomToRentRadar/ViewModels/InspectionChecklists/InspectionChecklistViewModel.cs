using System.ComponentModel;
using System.Net;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Localization;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.Models.InspectionChecklists;
using RoomToRentRadar.Services.InspectionChecklists;

namespace RoomToRentRadar.ViewModels.InspectionChecklists;

public sealed partial class InspectionChecklistViewModel(
    IInspectionChecklistService service, IAuthSessionState session, INavigationService navigation)
    : ObservableObject, IQueryAttributable
{
    private CancellationTokenSource? _request;
    private (Guid? UserId, long Epoch) _owner;
    private bool _active;
    private bool _saved;

    public string RoomId { get; private set; } = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RoomHeading))]
    private string _roomTitle = string.Empty;
    [ObservableProperty] private string _roomAddress = string.Empty;
    [ObservableProperty] private IReadOnlyList<InspectionChecklistItemViewModel> _items = [];
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isSaving;
    [ObservableProperty] private bool _hasConflict;
    private string? _errorResourceKey;

    public string? ErrorMessage => _errorResourceKey is { } key ? Text(key)
        : HasConflict ? Text("Inspection_Conflict") : null;
    public bool HasError => _errorResourceKey is not null || HasConflict;
    public bool HasItems => Items.Count > 0;
    public bool CanEdit => HasItems && !IsLoading && !IsSaving && IsCurrentOwner;
    public bool HasUnsavedChanges => Items.Any(item => item.HasChanges);
    public bool CanSave => CanEdit && HasUnsavedChanges && !HasConflict && Items.All(item => item.IsValid);
    public int CompletedCount => Items.Count(item => item.IsCompleted);
    public double Progress => Items.Count == 0 ? 0 : (double)CompletedCount / Items.Count;
    public string ProgressPercentageText => Progress.ToString("P0", LocalizationResourceManager.Instance.CurrentCulture);
    public string RoomHeading => string.IsNullOrWhiteSpace(RoomTitle) ? Text("Inspection_Title") : RoomTitle;
    public bool HasRoomAddress => !string.IsNullOrWhiteSpace(RoomAddress);
    public bool IsSaveAcknowledged => HasItems && IsCurrentOwner && !HasUnsavedChanges && !IsLoading && !IsSaving && !HasError && !HasConflict;
    public string ProgressText => string.Format(LocalizationResourceManager.Instance.CurrentCulture,
        Text("Inspection_Progress"), CompletedCount, Items.Count);
    public string SaveStatusText => Text(IsSaving ? "Inspection_Saving" : IsLoading ? "Inspection_Loading"
        : HasError || HasConflict ? "Inspection_StatusError"
        : !HasItems || !IsCurrentOwner ? "Inspection_StatusNotLoaded"
        : HasUnsavedChanges ? "Inspection_Unsaved"
        : IsSaveAcknowledged ? (_saved ? "Inspection_Saved" : "Inspection_UpToDate") : "Inspection_StatusNotLoaded");
    public bool IsCurrentOwner => _owner == Stamp && IsStudent;
    private (Guid?, long) Stamp => (session.CurrentUser?.Id, session.SessionEpoch);
    private bool IsStudent => session.IsAuthenticated && session.CurrentUser is { } user &&
        string.Equals(user.Role, UserRoleConstants.Student, StringComparison.OrdinalIgnoreCase);

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (!query.TryGetValue("roomId", out var value)) return;
        var roomId = Uri.UnescapeDataString(value?.ToString() ?? string.Empty).Trim();
        if (roomId == RoomId) return;
        ClearState();
        RoomId = roomId;
        RoomTitle = Decode(query, "title");
        RoomAddress = Decode(query, "address");
        OnPropertyChanged(nameof(HasRoomAddress));
    }

    public async Task ActivateAsync()
    {
        if (!_active)
        {
            if (_owner != Stamp) ClearState();
            _owner = Stamp;
            _active = true;
            session.CurrentUserChanged += OnSessionChanged;
            LocalizationResourceManager.Instance.PropertyChanged += OnLocalizationChanged;
        }
        await session.EnsureInitializedAsync();
        if (!_active) return;
        if (_owner != Stamp)
        {
            ClearState();
            _owner = Stamp;
        }
        if (!HasUnsavedChanges) await LoadAsync();
    }

    public void Deactivate()
    {
        _active = false;
        session.CurrentUserChanged -= OnSessionChanged;
        LocalizationResourceManager.Instance.PropertyChanged -= OnLocalizationChanged;
        CancelRequest();
    }

    [RelayCommand]
    public Task ReloadAsync() => LoadAsync();

    private async Task LoadAsync()
    {
        if (!_active || _request is not null) return;
        if (!IsStudent || string.IsNullOrWhiteSpace(RoomId))
        {
            _errorResourceKey = IsStudent ? "Inspection_NotFound" : "Inspection_SignIn";
            NotifyState();
            return;
        }
        if (!IsCurrentOwner || _owner.UserId is not { } userId) return;
        using var pending = new CancellationTokenSource();
        _request = pending;
        var owner = _owner;
        var roomId = RoomId;
        IsLoading = true;
        _errorResourceKey = null;
        NotifyState();
        try
        {
            var result = await service.GetAsync(roomId, (userId, owner.Epoch), pending.Token);
            if (IsCurrent(pending, owner, roomId))
            {
                SetItems(result);
                HasConflict = false;
            }
        }
        catch (OperationCanceledException) when (pending.IsCancellationRequested) { }
        catch (Exception ex) when (IsRequestError(ex))
        {
            if (IsCurrent(pending, owner, roomId)) _errorResourceKey = MapErrorKey(ex, saving: false);
        }
        finally { FinishRequest(pending); }
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    public async Task SaveAsync()
    {
        if (!CanSave || !IsCurrentOwner || _request is not null || !_active || _owner.UserId is not { } userId) return;
        var updates = Items.Where(item => item.HasChanges).Select(item => item.ToUpdate()).ToArray();
        using var pending = new CancellationTokenSource();
        _request = pending;
        var owner = _owner;
        var roomId = RoomId;
        IsSaving = true;
        _errorResourceKey = null;
        NotifyState();
        try
        {
            var result = await service.SaveAsync(roomId, updates, (userId, owner.Epoch), pending.Token);
            if (IsCurrent(pending, owner, roomId))
            {
                SetItems(result);
                _saved = true;
                HasConflict = false;
            }
        }
        catch (OperationCanceledException) when (pending.IsCancellationRequested) { }
        catch (Exception ex) when (IsRequestError(ex))
        {
            if (IsCurrent(pending, owner, roomId))
            {
                HasConflict = ex is HttpRequestException { StatusCode: HttpStatusCode.Conflict };
                _errorResourceKey = MapErrorKey(ex, saving: true);
            }
        }
        finally { FinishRequest(pending); }
    }

    [RelayCommand]
    public async Task GoBackAsync() => await navigation.GoToAsync("..");

    private void SetItems(InspectionChecklistDto result)
    {
        foreach (var item in Items) item.PropertyChanged -= OnItemChanged;
        Items = result.Items.Select(item => new InspectionChecklistItemViewModel(item)).ToArray();
        foreach (var item in Items) item.PropertyChanged += OnItemChanged;
    }

    private void OnItemChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(InspectionChecklistItemViewModel.IsCompleted) or nameof(InspectionChecklistItemViewModel.Note))
            NotifyState();
    }

    private bool IsCurrent(CancellationTokenSource request, (Guid?, long) owner, string roomId) =>
        _active && ReferenceEquals(_request, request) && owner == Stamp && RoomId == roomId && IsStudent;

    private void FinishRequest(CancellationTokenSource request)
    {
        if (!ReferenceEquals(_request, request)) return;
        _request = null;
        IsLoading = IsSaving = false;
        NotifyState();
    }

    private void CancelRequest()
    {
        var request = _request;
        _request = null;
        request?.Cancel();
        IsLoading = IsSaving = false;
        NotifyState();
    }

    private void ClearState()
    {
        CancelRequest();
        foreach (var item in Items) item.PropertyChanged -= OnItemChanged;
        Items = [];
        HasConflict = false;
        _errorResourceKey = null;
        _saved = false;
        NotifyState();
    }

    private void OnSessionChanged(object? sender, AuthUser? user) => Dispatch(() =>
    {
        if (!_active || _owner == Stamp) return;
        ClearState();
        _owner = Stamp;
        _ = LoadAsync();
    });

    private void OnLocalizationChanged(object? sender, PropertyChangedEventArgs args) => Dispatch(() =>
    {
        foreach (var item in Items) item.RefreshLocalization();
        NotifyState();
    });

    private void NotifyState()
    {
        foreach (var item in Items) item.IsEditable = CanEdit;
        foreach (var name in new[] { nameof(ErrorMessage), nameof(HasError), nameof(HasItems), nameof(CanEdit), nameof(HasUnsavedChanges),
            nameof(CanSave), nameof(CompletedCount), nameof(Progress), nameof(ProgressPercentageText), nameof(ProgressText),
            nameof(SaveStatusText), nameof(IsSaveAcknowledged), nameof(HasRoomAddress), nameof(RoomHeading) })
            OnPropertyChanged(name);
        SaveCommand.NotifyCanExecuteChanged();
    }

    private static string MapErrorKey(Exception ex, bool saving) => ex switch
    {
        HttpRequestException { StatusCode: HttpStatusCode.Conflict } => "Inspection_Conflict",
        HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden } => "Inspection_SignIn",
        HttpRequestException { StatusCode: HttpStatusCode.NotFound } => "Inspection_NotFound",
        _ => saving ? "Inspection_SaveError" : "Inspection_LoadError"
    };

    private static bool IsRequestError(Exception ex) => ex is HttpRequestException or IOException or
        OperationCanceledException or JsonException or TimeoutException;
    private static string Text(string key) => LocalizationResourceManager.Instance[key];
    private static string Decode(IDictionary<string, object> query, string key) =>
        query.TryGetValue(key, out var value) ? Uri.UnescapeDataString(value?.ToString() ?? string.Empty) : string.Empty;
    private static void Dispatch(Action action)
    {
#if ANDROID || IOS || MACCATALYST || WINDOWS
        if (MainThread.IsMainThread) action();
        else MainThread.BeginInvokeOnMainThread(action);
#else
        action();
#endif
    }
}
