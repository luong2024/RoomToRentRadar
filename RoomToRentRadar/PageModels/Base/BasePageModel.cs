using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Client.Adapters.Abstractions;

namespace RoomToRentRadar.PageModels.Base;

public partial class BasePageModel : ObservableObject
{
    private Func<Task<bool>>? _lastLoad;
    private bool _lastIsRefresh;
    private bool _lastShowSpinner = true;
    private Func<Task<bool>>? _pendingLoad;
    private bool _pendingIsRefresh;
    private bool _pendingShowSpinner = true;
    private bool _isRunning;
    private Exception? _lastException;

    [ObservableProperty]
    public partial ViewState State { get; set; } = ViewState.Loading;

    [ObservableProperty]
    public partial bool HasContent { get; set; }

    [ObservableProperty]
    public partial string ErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    public partial bool IsRefreshing { get; set; }

    public BasePageModel()
    {
        _ = new WeakLocalizationSubscription<BasePageModel>(this, static target => target.OnLocalizationChanged());
    }

    public async Task RunAsync(Func<Task<bool>> load, bool isRefresh = false, bool showSpinner = true)
    {
        _lastLoad = load;
        _lastIsRefresh = isRefresh;
        _lastShowSpinner = showSpinner;

        // Never drop a load: keep only the latest request and run it once the current one finishes (US04 AC2).
        if (_isRunning)
        {
            _pendingLoad = load;
            _pendingIsRefresh = isRefresh;
            _pendingShowSpinner = showSpinner;
            return;
        }

        _isRunning = true;
        var previousState = State;

        try
        {
            if (isRefresh)
            {
                if (showSpinner)
                {
                    IsRefreshing = true;
                }
            }
            else
            {
                IsLoading = true;
                State = ViewState.Loading;
            }

            var hasData = await load();

            HasContent = hasData;
            _lastException = null;
            ErrorMessage = string.Empty;
            State = hasData ? ViewState.Content : ViewState.Empty;
        }
        catch (OperationCanceledException)
        {
            State = previousState;
        }
        catch (Exception exception)
        {
            _lastException = exception;
            ErrorMessage = ErrorMessageMapper.Map(exception, null);
            State = exception is ApiException { IsNetworkError: true } && HasContent
                ? ViewState.Offline
                : ViewState.Error;
        }
        finally
        {
            IsLoading = false;
            IsRefreshing = false;
            _isRunning = false;
        }

        if (_pendingLoad is not null)
        {
            var pendingLoad = _pendingLoad;
            var pendingIsRefresh = _pendingIsRefresh;
            var pendingShowSpinner = _pendingShowSpinner;
            _pendingLoad = null;
            _pendingIsRefresh = false;
            _pendingShowSpinner = true;
            await RunAsync(pendingLoad, pendingIsRefresh, pendingShowSpinner);
        }
    }

    [RelayCommand]
    private Task RetryAsync() =>
        _lastLoad is null ? Task.CompletedTask : RunAsync(_lastLoad, _lastIsRefresh, _lastShowSpinner);

    protected virtual void OnLanguageChanged()
    {
    }

    private void OnLocalizationChanged()
    {
        if (_lastException is not null)
            ErrorMessage = ErrorMessageMapper.Map(_lastException, null);

        OnLanguageChanged();
    }
}
