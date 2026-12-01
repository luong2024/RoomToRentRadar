using System.Collections.ObjectModel;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Models;
using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Services.Auth;
using RoomToRentRadar.Services.ErrorHandling;
using RoomToRentRadar.Services.Navigation;

namespace RoomToRentRadar.ViewModels;

/// <summary>
/// Shared role-gated paged queue used by the moderation screens: one page of
/// items, a cursor for load-more, and the loading/content/empty/signed-out/denied/
/// error state machine with generation-guarded cancellation.
/// </summary>
public abstract partial class ModerationPagedViewModelBase<TItem> : ObservableObject
{
    protected const int PageSize = 20;

    private readonly AuthService _authService;
    private string? _nextCursor;
    private CancellationTokenSource? _activeLoadCts;
    private int _loadGeneration;

    protected ModerationPagedViewModelBase(
        AuthService authService,
        INavigationService navigationService,
        IErrorHandler errorHandler)
    {
        _authService = authService;
        NavigationService = navigationService;
        ErrorHandler = errorHandler;
        Message = string.Empty;
    }

    public ObservableCollection<TItem> Items { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoadingState))]
    [NotifyPropertyChangedFor(nameof(IsContentState))]
    [NotifyPropertyChangedFor(nameof(IsEmptyState))]
    [NotifyPropertyChangedFor(nameof(IsSignedOutState))]
    [NotifyPropertyChangedFor(nameof(IsDeniedState))]
    [NotifyPropertyChangedFor(nameof(IsErrorState))]
    [NotifyPropertyChangedFor(nameof(ShowMessageBanner))]
    public partial ModerationQueueState State { get; set; }

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial bool HasMore { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    [NotifyPropertyChangedFor(nameof(ShowMessageBanner))]
    public partial string Message { get; set; }

    public bool IsLoadingState => State == ModerationQueueState.Loading;

    public bool IsContentState => State == ModerationQueueState.Content;

    public bool IsEmptyState => State == ModerationQueueState.Empty;

    public bool IsSignedOutState => State == ModerationQueueState.SignedOut;

    public bool IsDeniedState => State == ModerationQueueState.Denied;

    public bool IsErrorState => State == ModerationQueueState.Error;

    public bool HasMessage => !string.IsNullOrEmpty(Message);

    /// <summary>
    /// True when a banner should show <see cref="Message"/>; error states render
    /// their own card, so the banner would duplicate the text there.
    /// </summary>
    public bool ShowMessageBanner => HasMessage && !IsErrorState;

    public abstract string QueueSummaryText { get; }

    public abstract string EmptyTitleText { get; }

    public abstract string EmptySubtitleText { get; }

    public abstract string LoadMoreText { get; }

    protected abstract string LoadErrorMessage { get; }

    protected abstract string LoadMoreErrorMessage { get; }

    protected INavigationService NavigationService { get; }

    protected IErrorHandler ErrorHandler { get; }

    protected AuthService AuthService => _authService;

    protected int LoadGeneration => _loadGeneration;

    protected virtual bool CanLoadMore => true;

    [RelayCommand]
    private Task SignInAsync() => NavigationService.GoToLoginAsync();

    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task LoadAsync(CancellationToken cancellationToken)
        => ReloadAsync(cancellationToken);

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task LoadMoreAsync(CancellationToken cancellationToken)
    {
        if (!HasMore || IsBusy || !CanLoadMore)
        {
            return;
        }

        var generation = _loadGeneration;
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _activeLoadCts = linkedCts;
        var token = linkedCts.Token;
        IsBusy = true;
        try
        {
            await LoadNextPageAsync(generation, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            if (generation != _loadGeneration)
            {
                return;
            }

            if (!TryHandleAccessFailure(ex))
            {
                Message = LoadMoreErrorMessage;
                ErrorHandler.HandleError(ex);
            }
        }
        finally
        {
            if (ReferenceEquals(_activeLoadCts, linkedCts))
            {
                _activeLoadCts = null;
            }

            if (generation == _loadGeneration)
            {
                IsBusy = false;
            }
        }
    }

    protected async Task ReloadAsync(CancellationToken cancellationToken)
    {
        CancelActiveLoads();
        var generation = ++_loadGeneration;
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _activeLoadCts = linkedCts;
        var token = linkedCts.Token;

        Message = string.Empty;
        Items.Clear();
        OnPropertyChanged(nameof(QueueSummaryText));
        _nextCursor = null;
        HasMore = false;
        State = ModerationQueueState.Loading;
        IsBusy = true;
        try
        {
            var role = await _authService.GetCurrentRoleAsync(token);
            if (generation != _loadGeneration)
            {
                return;
            }

            if (role is null)
            {
                State = ModerationQueueState.SignedOut;
                return;
            }

            if (role is not (AppUserRole.Moderator or AppUserRole.Admin))
            {
                State = ModerationQueueState.Denied;
                return;
            }

            await LoadNextPageAsync(generation, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            if (generation != _loadGeneration)
            {
                return;
            }

            if (!TryHandleAccessFailure(ex))
            {
                State = ModerationQueueState.Error;
                Message = LoadErrorMessage;
                ErrorHandler.HandleError(ex);
            }
        }
        finally
        {
            if (ReferenceEquals(_activeLoadCts, linkedCts))
            {
                _activeLoadCts = null;
            }

            if (generation == _loadGeneration)
            {
                IsBusy = false;
            }
        }
    }

    protected void CancelActiveLoads()
    {
        LoadMoreCommand.Cancel();
        try
        {
            _activeLoadCts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        _activeLoadCts = null;
    }

    protected void InvalidateActiveLoads()
    {
        CancelActiveLoads();
        _loadGeneration++;
        IsBusy = false;
    }

    protected bool TryHandleAccessFailure(Exception exception)
    {
        if (exception is not ApiException apiException)
        {
            return false;
        }

        switch (apiException.StatusCode)
        {
            case HttpStatusCode.Unauthorized:
                State = ModerationQueueState.SignedOut;
                return true;
            case HttpStatusCode.Forbidden:
                State = ModerationQueueState.Denied;
                return true;
            default:
                return false;
        }
    }

    protected Task LoadNextPageAsync(int generation, CancellationToken cancellationToken)
        => LoadPageAsync(_nextCursor, generation, cancellationToken);

    /// <summary>
    /// Fetches the page behind <paramref name="cursor"/>, appends new items and
    /// calls <see cref="CompletePage"/> with the next cursor.
    /// </summary>
    protected abstract Task LoadPageAsync(
        string? cursor,
        int generation,
        CancellationToken cancellationToken);

    protected void CompletePage(string? nextCursor, bool hasMore, int generation)
    {
        if (generation != _loadGeneration)
        {
            return;
        }

        _nextCursor = nextCursor;
        HasMore = hasMore && nextCursor is not null;
        State = Items.Count == 0 ? ModerationQueueState.Empty : ModerationQueueState.Content;
        OnPropertyChanged(nameof(QueueSummaryText));
    }

    partial void OnStateChanged(ModerationQueueState value) => OnStateChangedCore(value);

    protected virtual void OnStateChangedCore(ModerationQueueState value)
    {
    }
}
