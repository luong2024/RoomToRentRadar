using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Localization;
using RoomToRentRadar.Core.Models.Authentication;

namespace RoomToRentRadar.ViewModels.Deposits;

/// <summary>
/// Shared lifecycle, localization reactivity, and SessionEpoch isolation base for deposit payment ViewModels.
/// Guarantees that logout, account switch, or same-account re-login immediately cancels in-flight work
/// and clears in-memory payment state without leaking event subscriptions.
/// </summary>
public abstract partial class DepositScreenViewModelBase : ObservableObject
{
    private (Guid? UserId, long Epoch) _activeSession;
    private bool _hasActivatedOnce;
    private bool _isActive;

    protected IAuthSessionState SessionState { get; }

    protected TimeProvider TimeProvider { get; }

    protected (Guid? UserId, long Epoch) CurrentSessionStamp =>
        (SessionState.CurrentUser?.Id, SessionState.SessionEpoch);

    protected (Guid? UserId, long Epoch) ActiveSession => _activeSession;

    protected bool IsActive => _isActive;

    protected bool IsStudentSession =>
        SessionState.IsAuthenticated &&
        SessionState.CurrentUser is { } user &&
        string.Equals(user.Role, UserRoleConstants.Student, StringComparison.OrdinalIgnoreCase);

    protected DepositScreenViewModelBase(
        IAuthSessionState sessionState,
        TimeProvider? timeProvider = null)
    {
        SessionState = sessionState ?? throw new ArgumentNullException(nameof(sessionState));
        TimeProvider = timeProvider ?? TimeProvider.System;
    }

    protected bool IsCurrentSession((Guid? UserId, long Epoch) stamp) =>
        stamp.UserId.HasValue &&
        SessionState.IsAuthenticated &&
        stamp == CurrentSessionStamp;

    public virtual void Activate()
    {
        if (_isActive)
        {
            return;
        }

        if (_hasActivatedOnce && _activeSession != CurrentSessionStamp)
        {
            ClearSessionState();
        }

        _activeSession = CurrentSessionStamp;
        _hasActivatedOnce = true;
        _isActive = true;
        SessionState.CurrentUserChanged += OnCurrentUserChanged;
        LocalizationResourceManager.Instance.PropertyChanged += OnLocalizationChanged;
        OnActivated();
    }

    public virtual void Deactivate()
    {
        if (!_isActive)
        {
            return;
        }

        SessionState.CurrentUserChanged -= OnCurrentUserChanged;
        LocalizationResourceManager.Instance.PropertyChanged -= OnLocalizationChanged;
        _isActive = false;
        OnDeactivated();
    }

    protected virtual void OnActivated()
    {
    }

    protected virtual void OnDeactivated()
    {
    }

    protected virtual void ClearSessionState()
    {
    }

    protected virtual void OnLocalizationUpdated()
    {
    }

    private void OnCurrentUserChanged(object? sender, AuthUser? user)
    {
        void HandleSessionChange()
        {
            if (!_isActive || _activeSession == CurrentSessionStamp)
            {
                return;
            }

            ClearSessionState();
            _activeSession = CurrentSessionStamp;
            OnSessionChangedAfterClear();
        }

        DispatchToUiThread(HandleSessionChange);
    }

    protected virtual void OnSessionChangedAfterClear()
    {
    }

    private void OnLocalizationChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_isActive)
        {
            return;
        }

        DispatchToUiThread(() =>
        {
            if (_isActive)
            {
                OnLocalizationUpdated();
            }
        });
    }

    protected static void DispatchToUiThread(Action action)
    {
#if ANDROID || IOS || MACCATALYST || WINDOWS
        try
        {
            if (MainThread.IsMainThread)
            {
                action();
            }
            else
            {
                MainThread.BeginInvokeOnMainThread(action);
            }
        }
        catch
        {
            action();
        }
#else
        action();
#endif
    }

    protected static string Text(string key) => LocalizationResourceManager.Instance[key];

    protected static string FormatText(string key, params object[] args)
    {
        var template = Text(key);
        try
        {
            return string.Format(LocalizationResourceManager.Instance.CurrentCulture, template, args);
        }
        catch (FormatException)
        {
            return template;
        }
    }
}
