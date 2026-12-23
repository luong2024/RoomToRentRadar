using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Localization;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.Services.RentalConfirmations;

namespace RoomToRentRadar.ViewModels.RentalConfirmations;

public abstract partial class RentalScreenViewModel(IAuthSessionState session) : ObservableObject
{
    private CancellationTokenSource? _load;
    private (Guid? UserId, long Epoch) _activeSession;
    private bool _isActive;

    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasLoadError))] private string? _loadError;
    public bool HasLoadError => LoadError is not null;

    protected (Guid? UserId, long Epoch) SessionStamp => (session.CurrentUser?.Id, session.SessionEpoch);
    protected string? CurrentRole => session.CurrentUser?.Role;
    protected (Guid? UserId, long Epoch) ActiveSession => _activeSession;
    protected bool IsCurrentSession((Guid? UserId, long Epoch) stamp) =>
        stamp.UserId.HasValue && session.IsAuthenticated && stamp == SessionStamp;

    public void Activate()
    {
        if (_isActive)
            return;
        if (_activeSession != SessionStamp)
            ClearSessionData();
        _activeSession = SessionStamp;
        _isActive = true;
        session.CurrentUserChanged += OnCurrentUserChanged;
    }

    public virtual void Deactivate()
    {
        session.CurrentUserChanged -= OnCurrentUserChanged;
        _isActive = false;
        CancelLoad();
    }

    protected async Task LoadAsync<T>(Func<CancellationToken, Task<T>> fetch, Action<T> apply)
    {
        var stamp = ActiveSession;
        if (_load is not null || !IsCurrentSession(stamp))
            return;
        using var pending = new CancellationTokenSource();
        _load = pending;
        IsLoading = true;
        LoadError = null;
        try
        {
            var result = await fetch(pending.Token);
            if (ReferenceEquals(_load, pending) && IsCurrentSession(stamp))
                apply(result);
        }
        catch (OperationCanceledException) when (pending.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or OperationCanceledException
            or System.Text.Json.JsonException)
        {
            if (ReferenceEquals(_load, pending) && IsCurrentSession(stamp))
                LoadError = Text(exception is RentalRequestException { StatusCode: HttpStatusCode.NotFound }
                    ? "Rental_NotFound" : "Rental_LoadError");
        }
        finally
        {
            if (ReferenceEquals(_load, pending))
            {
                _load = null;
                IsLoading = false;
            }
        }
    }

    protected void CancelLoad()
    {
        var pending = _load;
        _load = null;
        pending?.Cancel();
        IsLoading = false;
    }

    protected virtual void ClearSessionData() => LoadError = null;

    private void OnCurrentUserChanged(object? sender, AuthUser? user)
    {
        void ClearIfChanged()
        {
            if (!_isActive || _activeSession == SessionStamp)
                return;
            CancelLoad();
            ClearSessionData();
            _activeSession = SessionStamp;
        }
#if ANDROID || IOS || MACCATALYST || WINDOWS
        MainThread.BeginInvokeOnMainThread(ClearIfChanged);
#else
        ClearIfChanged();
#endif
    }

    internal static string Text(string key) => LocalizationResourceManager.Instance[key];
}
