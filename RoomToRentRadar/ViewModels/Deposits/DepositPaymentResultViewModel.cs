using System.Net;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Fonts;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Localization;
using RoomToRentRadar.Models.Deposits;
using RoomToRentRadar.Services.Deposits;

namespace RoomToRentRadar.ViewModels.Deposits;

/// <summary>
/// Manages the US21 / T21.2 Payment Result screen: Backend-authoritative status verification,
/// server reconciliation on return/resume, single-flight bounded polling with Retry-After respect,
/// monotonic state updates (stale responses never overwrite newer/terminal states),
/// strict session isolation, and controlled retry eligibility.
/// </summary>
public sealed partial class DepositPaymentResultViewModel : DepositScreenViewModelBase, IQueryAttributable
{
    public const string TransactionIdQueryKey = DepositNavigationKeys.TransactionIdQueryKey;

    private static readonly IReadOnlyList<TimeSpan> DefaultPollingIntervals =
    [
        TimeSpan.FromSeconds(3),
        TimeSpan.FromSeconds(4),
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(6),
        TimeSpan.FromSeconds(8)
    ];

    private readonly IDepositPaymentService _depositPaymentService;
    private readonly IDepositAttemptStore _attemptStore;
    private readonly ISandboxPaymentUrlValidator _urlValidator;
    private readonly IPaymentBrowserLauncher _browserLauncher;
    private readonly IDepositPaymentCallbackCoordinator _callbackCoordinator;
    private readonly INavigationService _navigationService;
    private readonly IReadOnlyList<TimeSpan> _pollingIntervals;
    private readonly Func<TimeSpan, CancellationToken, Task> _delayAsync;

    private Guid _transactionId;
    private bool _triggerInitialReconcile;
    private (DepositTransactionDto Snapshot, (Guid? UserId, long Epoch) Session)? _initialSnapshot;
    private CancellationTokenSource? _fetchCts;
    private CancellationTokenSource? _pollingCts;
    private long _requestSequence;
    private long _latestAppliedSequence;
    private DateTimeOffset? _reconcileCooldownUntilUtc;
    private int _pollingActiveFlag;

    internal Task? ActivePollingTask { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(HasTransaction),
        nameof(ParsedStatus),
        nameof(StatusSemanticKey),
        nameof(StatusIconGlyph),
        nameof(StatusBadgeText),
        nameof(StatusTitle),
        nameof(StatusDescription),
        nameof(TransactionIdDisplay),
        nameof(TransactionCodeDisplay),
        nameof(RoomTitleDisplay),
        nameof(RoomIdDisplay),
        nameof(DepositAmountDisplay),
        nameof(CurrencyDisplay),
        nameof(ProviderDisplay),
        nameof(CreatedAtDisplay),
        nameof(ExpiresAtDisplay),
        nameof(HasExpiresAt),
        nameof(PaidAtDisplay),
        nameof(HasPaidAt),
        nameof(LastVerifiedAtDisplay),
        nameof(HasLastVerifiedAt),
        nameof(SafeFailureReason),
        nameof(HasSafeFailureReason),
        nameof(ShowRentalNotConfirmedNotice),
        nameof(ShowPaymentOptions), nameof(ShowContinuePaymentButton), nameof(CanCancelDeposit),
        nameof(ShowConfirmUpdatedAmountButton),
        nameof(ShowRefreshButton),
        nameof(ShowRetryNewDepositButton),
        nameof(CanRefresh))]
    public partial DepositTransactionDto? Transaction { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(IsBusy),
        nameof(CanRefresh),
        nameof(ShowPaymentOptions), nameof(ShowContinuePaymentButton), nameof(CanCancelDeposit),
        nameof(ShowConfirmUpdatedAmountButton),
        nameof(ShowRefreshButton),
        nameof(ShowRetryNewDepositButton))]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(IsBusy),
        nameof(CanRefresh),
        nameof(ShowPaymentOptions), nameof(ShowContinuePaymentButton), nameof(CanCancelDeposit),
        nameof(ShowConfirmUpdatedAmountButton),
        nameof(ShowRefreshButton),
        nameof(ShowRetryNewDepositButton))]
    public partial bool IsReconciling { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPollingNotice))]
    public partial bool IsPolling { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError), nameof(ShowRefreshButton))]
    public partial string? ErrorMessage { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPollingNotice))]
    public partial string? PollingNotice { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPaymentOptions), nameof(ShowContinuePaymentButton), nameof(CanCancelDeposit), nameof(ShowConfirmUpdatedAmountButton))]
    private partial bool RequiresAmountReconfirmation { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(ShowPaymentOptions), nameof(ShowContinuePaymentButton), nameof(CanCancelDeposit),
        nameof(ShowConfirmUpdatedAmountButton),
        nameof(ShowRetryNewDepositButton))]
    private partial bool IsAttemptStateAvailable { get; set; }

    public DepositPaymentResultViewModel(
        IDepositPaymentService depositPaymentService,
        IDepositAttemptStore attemptStore,
        ISandboxPaymentUrlValidator urlValidator,
        IPaymentBrowserLauncher browserLauncher,
        IDepositPaymentCallbackCoordinator callbackCoordinator,
        INavigationService navigationService,
        IAuthSessionState sessionState,
        TimeProvider? timeProvider = null,
        IReadOnlyList<TimeSpan>? pollingIntervals = null,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null)
        : base(sessionState, timeProvider)
    {
        _depositPaymentService = depositPaymentService ?? throw new ArgumentNullException(nameof(depositPaymentService));
        _attemptStore = attemptStore ?? throw new ArgumentNullException(nameof(attemptStore));
        _urlValidator = urlValidator ?? throw new ArgumentNullException(nameof(urlValidator));
        _browserLauncher = browserLauncher ?? throw new ArgumentNullException(nameof(browserLauncher));
        _callbackCoordinator = callbackCoordinator ?? throw new ArgumentNullException(nameof(callbackCoordinator));
        _navigationService = navigationService ?? throw new ArgumentNullException(nameof(navigationService));
        _pollingIntervals = pollingIntervals ?? DefaultPollingIntervals;
        _delayAsync = delayAsync ?? ((delay, ct) => Task.Delay(delay, ct));
    }

    public Guid TransactionId => _transactionId;

    public bool HasTransaction => Transaction is not null;

    public bool IsBusy => IsLoading || IsReconciling || IsCancelling;

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public bool HasPollingNotice => IsPolling || !string.IsNullOrWhiteSpace(PollingNotice);

    public DepositTransactionStatus ParsedStatus =>
        Transaction?.ParsedStatus ?? DepositTransactionStatus.Unknown;

    public string StatusSemanticKey
    {
        get
        {
            if (Transaction is null)
            {
                return "Unknown";
            }

            if (Transaction.IsConfirmedCancelled)
            {
                return "Cancelled";
            }

            return ParsedStatus switch
            {
                DepositTransactionStatus.Succeeded => "Succeeded",
                DepositTransactionStatus.Pending or DepositTransactionStatus.Initiating => "Pending",
                DepositTransactionStatus.Unknown => "Unknown",
                DepositTransactionStatus.Failed => "Failed",
                DepositTransactionStatus.Expired => "Expired",
                DepositTransactionStatus.RequiresManualReview => "ManualReview",
                _ => "Unrecognized"
            };
        }
    }

    public string StatusIconGlyph => StatusSemanticKey switch
    {
        "Succeeded" => FluentUI.checkmark_circle_24_regular,
        "Pending" => FluentUI.clock_24_regular,
        "Unknown" => FluentUI.question_circle_24_regular,
        "Failed" => FluentUI.error_circle_24_regular,
        "Cancelled" => FluentUI.dismiss_circle_24_regular,
        "Expired" => FluentUI.warning_24_regular,
        "ManualReview" => FluentUI.info_24_regular,
        _ => FluentUI.question_circle_24_regular
    };

    public string StatusBadgeText => StatusSemanticKey switch
    {
        "Succeeded" => Text("Deposit_Status_Succeeded"),
        "Pending" => Text("Deposit_Status_Pending"),
        "Unknown" => Text("Deposit_Status_Unknown"),
        "Failed" => Text("Deposit_Status_Failed"),
        "Cancelled" => Text("Deposit_Status_Cancelled"),
        "Expired" => Text("Deposit_Status_Expired"),
        "ManualReview" => Text("Deposit_Status_ManualReview"),
        _ => Text("Deposit_Status_Unrecognized")
    };

    public string StatusTitle => StatusSemanticKey switch
    {
        "Succeeded" => Text("Deposit_Result_Title_Succeeded"),
        "Pending" => Text("Deposit_Result_Title_Pending"),
        "Unknown" => Text("Deposit_Result_Title_Unknown"),
        "Failed" => Text("Deposit_Result_Title_Failed"),
        "Cancelled" => Text("Deposit_Result_Title_Cancelled"),
        "Expired" => Text("Deposit_Result_Title_Expired"),
        "ManualReview" => Text("Deposit_Result_Title_ManualReview"),
        _ => Text("Deposit_Result_Title_Unrecognized")
    };

    public string StatusDescription => StatusSemanticKey switch
    {
        "Succeeded" => Text("Deposit_Result_Desc_Succeeded"),
        "Pending" => Text("Deposit_Result_Desc_Pending"),
        "Unknown" => Text("Deposit_Result_Desc_Unknown"),
        "Failed" => Text("Deposit_Result_Desc_Failed"),
        "Cancelled" => Text("Deposit_Result_Desc_Cancelled"),
        "Expired" => Text("Deposit_Result_Desc_Expired"),
        "ManualReview" => Text("Deposit_Result_Desc_ManualReview"),
        _ => Text("Deposit_Result_Desc_Unrecognized")
    };

    public string TransactionIdDisplay =>
        Transaction is not null ? Transaction.TransactionId.ToString("D") : (_transactionId != Guid.Empty ? _transactionId.ToString("D") : string.Empty);

    public string TransactionCodeDisplay => Transaction?.TransactionCode ?? string.Empty;

    public string RoomTitleDisplay => Transaction?.RoomTitle ?? string.Empty;

    public string RoomIdDisplay => Transaction?.RoomId ?? string.Empty;

    public string DepositAmountDisplay => Transaction is not null
        ? DepositCurrencyFormatter.FormatAmount(
            Transaction.AmountVnd,
            Transaction.Currency,
            LocalizationResourceManager.Instance.CurrentCulture)
        : string.Empty;

    public string CurrencyDisplay => Transaction?.Currency ?? DepositCheckoutSummary.DefaultCurrency;

    public string ProviderDisplay =>
        !string.IsNullOrWhiteSpace(Transaction?.Provider)
            ? Transaction.Provider.Trim()
            : DepositCheckoutSummary.DefaultProviderDisplay;

    public string CreatedAtDisplay => FormatTimestamp(Transaction?.CreatedAtUtc);

    public bool HasExpiresAt =>
        Transaction is not null && !ParsedStatus.IsFinalizedSettlement();

    public string ExpiresAtDisplay => FormatTimestamp(Transaction?.ExpiresAtUtc);

    public bool HasPaidAt => Transaction?.PaidAtUtc is not null;

    public string PaidAtDisplay => FormatTimestamp(Transaction?.PaidAtUtc);

    public bool HasLastVerifiedAt => Transaction?.LastReconciledAtUtc is not null;

    public string LastVerifiedAtDisplay => FormatTimestamp(Transaction?.LastReconciledAtUtc);

    public string? SafeFailureReason =>
        Transaction is null ? null : DepositErrorMapper.MapSafeFailureReason(Transaction);

    public bool HasSafeFailureReason => !string.IsNullOrWhiteSpace(SafeFailureReason);

    public bool ShowRentalNotConfirmedNotice =>
        Transaction is not null && ParsedStatus == DepositTransactionStatus.Succeeded;

    public bool ShowPaymentOptions =>
        !IsCancelling &&
        IsAttemptStateAvailable &&
        !RequiresAmountReconfirmation &&
        Transaction is { IsSandboxEnvironment: true } tx &&
        tx.ParsedStatus.CanContinuePayment(tx.ExpiresAtUtc, TimeProvider.GetUtcNow());

    public bool ShowContinuePaymentButton =>
        !IsBusy &&
        IsAttemptStateAvailable &&
        !RequiresAmountReconfirmation &&
        Transaction is { } tx &&
        tx.ParsedStatus.CanContinuePayment(tx.ExpiresAtUtc, TimeProvider.GetUtcNow()) &&
        _urlValidator.TryValidate(tx.PaymentUrl, out _, out _);

    public bool ShowConfirmUpdatedAmountButton =>
        !IsBusy && IsAttemptStateAvailable && RequiresAmountReconfirmation &&
        Transaction is not null && !ParsedStatus.IsTerminal();

    public bool ShowRefreshButton =>
        !IsBusy &&
        _transactionId != Guid.Empty &&
        (Transaction is null || !ParsedStatus.IsFinalizedSettlement());

    public bool CanRefresh => !IsBusy && _transactionId != Guid.Empty;

    /// <summary>
    /// Allows starting a new deposit transaction ONLY when Backend explicitly confirmed Failed or Expired.
    /// Never permits creating a new transaction for Pending, Initiating, Unknown, Unrecognized, Succeeded, or ManualReview.
    /// </summary>
    public bool ShowRetryNewDepositButton =>
        !IsBusy &&
        IsAttemptStateAvailable &&
        Transaction is not null &&
        ParsedStatus.CanCreateReplacementTransaction() &&
        !string.IsNullOrWhiteSpace(Transaction.RoomId);

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query is null)
        {
            return;
        }

        if (query.TryGetValue(TransactionIdQueryKey, out var rawTxId))
        {
            var parsed = Guid.TryParse(rawTxId?.ToString(), out var id) ? id : Guid.Empty;
            if (parsed != _transactionId)
            {
                if (IsActive && _transactionId != Guid.Empty)
                {
                    _callbackCoordinator.SetResultScreenActive(_transactionId, isActive: false);
                }

                StopAllOperations();
                ResetTransactionState();
                _transactionId = parsed;

                if (IsActive && _transactionId != Guid.Empty)
                {
                    _callbackCoordinator.SetResultScreenActive(_transactionId, isActive: true);
                }
            }
        }

        if (query.TryGetValue(DepositNavigationKeys.TriggerReconcileParameter, out var rawTrigger))
        {
            _triggerInitialReconcile = rawTrigger is true ||
                string.Equals(rawTrigger?.ToString(), "true", StringComparison.OrdinalIgnoreCase);
        }

        if (query.TryGetValue(DepositNavigationKeys.InitialTransactionParameter, out var rawSnapshot) &&
            rawSnapshot is DepositTransactionDto snapshot &&
            snapshot.TransactionId == _transactionId)
        {
            _initialSnapshot = (snapshot, CurrentSessionStamp);
        }
    }

    [RelayCommand]
    public async Task InitializeAndVerifyAsync()
    {
        var stamp = ActiveSession;
        if (!IsCurrentSession(stamp))
        {
            ErrorMessage = Text("Deposit_Error_SessionExpired");
            return;
        }

        if (_transactionId == Guid.Empty)
        {
            ErrorMessage = Text("Deposit_Error_TransactionNotFound");
            return;
        }

        if (_initialSnapshot is { } initial)
        {
            _initialSnapshot = null;
            if (IsCurrentSession(initial.Session) &&
                initial.Snapshot.StudentId == stamp.UserId)
            {
                var seq = Interlocked.Increment(ref _requestSequence);
                await ApplyTransactionIfFreshAsync(initial.Snapshot, seq, stamp);
            }
        }

        var shouldReconcile = _triggerInitialReconcile ||
            Transaction is null ||
            ParsedStatus.RequiresStatusRefresh();
        _triggerInitialReconcile = false;

        if (shouldReconcile && (Transaction is null || !ParsedStatus.IsFinalizedSettlement()))
        {
            await VerifyWithBackendAsync(preferReconcile: true, startPollingAfter: true);
        }
        else
        {
            await VerifyWithBackendAsync(preferReconcile: false, startPollingAfter: true);
        }
    }

    [RelayCommand]
    public async Task RefreshStatusAsync()
    {
        if (!CanRefresh || !IsCurrentSession(ActiveSession))
        {
            return;
        }

        await VerifyWithBackendAsync(preferReconcile: true, startPollingAfter: true);
    }

    [RelayCommand]
    public async Task ContinueSandboxPaymentAsync()
    {
        var stamp = ActiveSession;
        if (!ShowContinuePaymentButton || Transaction is not { } tx || !IsCurrentSession(stamp))
        {
            return;
        }

        if (!_urlValidator.TryValidate(tx.PaymentUrl, out var validatedUri, out _) || validatedUri is null)
        {
            ErrorMessage = Text("Deposit_Error_InvalidPaymentUrl");
            return;
        }

        ErrorMessage = null;
        _callbackCoordinator.MarkBrowserPaymentLaunched(tx.TransactionId, tx.TransactionCode, tx.RoomId);

        var opened = await _browserLauncher.OpenSandboxPaymentAsync(validatedUri);
        if (!IsCurrentSession(stamp))
        {
            return;
        }

        if (!opened)
        {
            ErrorMessage = Text("Deposit_Error_BrowserLaunchFailed");
        }
    }

    [RelayCommand]
    private async Task ConfirmUpdatedAmountAsync()
    {
        if (!ShowConfirmUpdatedAmountButton || Transaction is not { } tx || !IsCurrentSession(ActiveSession))
        {
            return;
        }

        try
        {
            await _navigationService.GoToAsync(
                $"../{AppRoutes.DepositCheckout}?{DepositNavigationKeys.RoomIdQueryKey}={Uri.EscapeDataString(tx.RoomId)}");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            ErrorMessage = Text("Deposit_Error_NavigationFailed");
        }
    }

    [RelayCommand]
    public async Task RetryNewDepositAsync()
    {
        var stamp = ActiveSession;
        if (!ShowRetryNewDepositButton || Transaction is not { } tx || !IsCurrentSession(stamp))
        {
            return;
        }

        StopAllOperations();
        _callbackCoordinator.ClearPendingBrowserHandoff(tx.TransactionId);

        try
        {
            if (stamp.UserId.HasValue)
            {
                await _attemptStore.RemoveAttemptForRoomAsync(stamp.UserId.Value, tx.RoomId);
            }
        }
        catch (DepositAttemptStorageException ex)
        {
            ErrorMessage = DepositErrorMapper.MapException(ex);
            return;
        }

        var route = $"../{AppRoutes.DepositCheckout}?{DepositNavigationKeys.RoomIdQueryKey}={Uri.EscapeDataString(tx.RoomId)}&{DepositNavigationKeys.FreshAttemptQueryKey}=true";
        try
        {
            await _navigationService.GoToAsync(route);
        }
        catch
        {
            ErrorMessage = Text("Deposit_Error_NavigationFailed");
        }
    }

    [RelayCommand]
    public async Task BackToRoomDetailsAsync()
    {
        StopAllOperations();
        try
        {
            await _navigationService.GoToAsync("..");
        }
        catch
        {
            ErrorMessage = Text("Deposit_Error_NavigationFailed");
        }
    }

    protected override void OnActivated()
    {
        base.OnActivated();
        _callbackCoordinator.ReturnSignalReceived += OnReturnSignalReceived;
        if (_transactionId != Guid.Empty)
        {
            _callbackCoordinator.SetResultScreenActive(_transactionId, isActive: true);
        }
    }

    protected override void OnDeactivated()
    {
        _callbackCoordinator.ReturnSignalReceived -= OnReturnSignalReceived;
        if (_transactionId != Guid.Empty)
        {
            _callbackCoordinator.SetResultScreenActive(_transactionId, isActive: false);
        }

        StopAllOperations();
        base.OnDeactivated();
    }

    protected override void ClearSessionState()
    {
        StopAllOperations();
        ResetTransactionState();
        base.ClearSessionState();
    }

    protected override void OnLocalizationUpdated()
    {
        OnPropertyChanged(nameof(StatusBadgeText));
        OnPropertyChanged(nameof(StatusTitle));
        OnPropertyChanged(nameof(StatusDescription));
        OnPropertyChanged(nameof(DepositAmountDisplay));
        OnPropertyChanged(nameof(CreatedAtDisplay));
        OnPropertyChanged(nameof(ExpiresAtDisplay));
        OnPropertyChanged(nameof(PaidAtDisplay));
        OnPropertyChanged(nameof(LastVerifiedAtDisplay));
        OnPropertyChanged(nameof(SafeFailureReason));
    }

    private void OnReturnSignalReceived(object? sender, DepositReturnSignal signal)
    {
        if (!IsActive ||
            signal.TransactionId != _transactionId ||
            !IsCurrentSession((signal.UserId, signal.SessionEpoch)))
        {
            return;
        }

        DispatchToUiThread(() =>
        {
            if (!IsActive ||
                signal.TransactionId != _transactionId ||
                !IsCurrentSession((signal.UserId, signal.SessionEpoch)))
            {
                return;
            }

            if (Transaction is not null && ParsedStatus.IsFinalizedSettlement())
            {
                return;
            }

            _ = TriggerReturnReconciliationSafeAsync();
        });
    }

    private async Task TriggerReturnReconciliationSafeAsync()
    {
        try
        {
            await VerifyWithBackendAsync(preferReconcile: true, startPollingAfter: true);
        }
        catch
        {
            // Errors are captured inside VerifyWithBackendAsync.
        }
    }

    internal async Task VerifyWithBackendAsync(bool preferReconcile, bool startPollingAfter)
    {
        var stamp = ActiveSession;
        if (!IsCurrentSession(stamp) || _transactionId == Guid.Empty)
        {
            return;
        }

        // Stop any existing polling loop while an explicit verification runs.
        StopPolling();
        CancelFetch();

        var fetchCts = new CancellationTokenSource();
        _fetchCts = fetchCts;
        var requestSeq = Interlocked.Increment(ref _requestSequence);

        var canCallReconcile = preferReconcile &&
            (Transaction is null || !ParsedStatus.IsFinalizedSettlement()) &&
            (_reconcileCooldownUntilUtc is null || TimeProvider.GetUtcNow() >= _reconcileCooldownUntilUtc.Value);

        if (canCallReconcile)
        {
            IsReconciling = true;
        }
        else
        {
            IsLoading = true;
        }

        ErrorMessage = null;
        PollingNotice = null;

        var rateLimited = false;
        var hardStopError = false;

        try
        {
            DepositTransactionDto result;
            if (canCallReconcile)
            {
                try
                {
                    result = await _depositPaymentService.ReconcilePaymentAsync(_transactionId, fetchCts.Token);
                }
                catch (DepositApiException reconcileEx) when (
                    reconcileEx.StatusCode is HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout)
                {
                    // Reconcile timed out or gateway temporarily unavailable: preserve current status
                    // and attempt a lightweight GET to load persisted snapshot without marking Failed.
                    ErrorMessage = DepositErrorMapper.MapApiException(reconcileEx, isTransactionLookup: true);
                    result = await _depositPaymentService.GetDepositTransactionAsync(_transactionId, fetchCts.Token);
                    await ApplyTransactionIfFreshAsync(result, requestSeq, stamp, preserveExistingError: true);
                    if (startPollingAfter && IsActive && IsCurrentSession(stamp) && ParsedStatus.RequiresStatusRefresh())
                    {
                        StartBoundedPolling(stamp);
                    }

                    return;
                }
            }
            else
            {
                result = await _depositPaymentService.GetDepositTransactionAsync(_transactionId, fetchCts.Token);
            }

            if (!ReferenceEquals(_fetchCts, fetchCts) || !IsCurrentSession(stamp))
            {
                return;
            }

            await ApplyTransactionIfFreshAsync(result, requestSeq, stamp);
        }
        catch (OperationCanceledException) when (fetchCts.IsCancellationRequested)
        {
            hardStopError = true;
        }
        catch (DepositApiException apiEx)
        {
            if (ReferenceEquals(_fetchCts, fetchCts) && IsCurrentSession(stamp))
            {
                ErrorMessage = DepositErrorMapper.MapApiException(apiEx, isTransactionLookup: true);

                if (apiEx.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    rateLimited = true;
                    _reconcileCooldownUntilUtc = TimeProvider.GetUtcNow().Add(apiEx.RetryAfter ?? TimeSpan.FromSeconds(15));
                }
                else if (apiEx.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
                {
                    hardStopError = true;
                }
            }
        }
        catch (Exception ex) when (ex is TimeoutException or HttpRequestException or IOException or JsonException)
        {
            if (ReferenceEquals(_fetchCts, fetchCts) && IsCurrentSession(stamp))
            {
                // Network failure or timeout must NEVER mark the deposit transaction as Failed.
                ErrorMessage = DepositErrorMapper.MapException(ex, isTransactionLookup: true);
            }
        }
        finally
        {
            if (ReferenceEquals(_fetchCts, fetchCts))
            {
                _fetchCts = null;
                IsLoading = false;
                IsReconciling = false;
            }

            fetchCts.Dispose();
        }

        if (startPollingAfter &&
            !rateLimited &&
            !hardStopError &&
            IsActive &&
            IsCurrentSession(stamp) &&
            Transaction is not null &&
            ParsedStatus.RequiresStatusRefresh())
        {
            StartBoundedPolling(stamp);
        }
    }

    private void StartBoundedPolling((Guid? UserId, long Epoch) stamp)
    {
        if (_pollingIntervals.Count == 0 || !IsActive || !IsCurrentSession(stamp))
        {
            return;
        }

        // Strict single-flight guard: never allow concurrent polling loops.
        if (Interlocked.CompareExchange(ref _pollingActiveFlag, 1, 0) != 0)
        {
            return;
        }

        var pollCts = new CancellationTokenSource();
        _pollingCts = pollCts;
        IsPolling = true;
        PollingNotice = Text("Deposit_Result_PollingActive");

        ActivePollingTask = RunBoundedPollingLoopAsync(stamp, pollCts);
    }

    private async Task RunBoundedPollingLoopAsync((Guid? UserId, long Epoch) stamp, CancellationTokenSource pollCts)
    {
        try
        {
            for (var index = 0; index < _pollingIntervals.Count; index++)
            {
                try
                {
                    await _delayAsync(_pollingIntervals[index], pollCts.Token);
                }
                catch (OperationCanceledException) when (pollCts.IsCancellationRequested)
                {
                    return;
                }

                if (pollCts.IsCancellationRequested || !IsActive || !IsCurrentSession(stamp))
                {
                    return;
                }

                if (Transaction is not null && !ParsedStatus.RequiresStatusRefresh())
                {
                    return;
                }

                var isLastAttempt = index == _pollingIntervals.Count - 1;
                var canReconcileOnFinalTick = isLastAttempt &&
                    (_reconcileCooldownUntilUtc is null || TimeProvider.GetUtcNow() >= _reconcileCooldownUntilUtc.Value);

                var requestSeq = Interlocked.Increment(ref _requestSequence);
                try
                {
                    var latest = canReconcileOnFinalTick
                        ? await _depositPaymentService.ReconcilePaymentAsync(_transactionId, pollCts.Token)
                        : await _depositPaymentService.GetDepositTransactionAsync(_transactionId, pollCts.Token);

                    if (pollCts.IsCancellationRequested || !IsActive || !IsCurrentSession(stamp))
                    {
                        return;
                    }

                    await ApplyTransactionIfFreshAsync(latest, requestSeq, stamp);

                    if (!ParsedStatus.RequiresStatusRefresh())
                    {
                        PollingNotice = null;
                        return;
                    }
                }
                catch (OperationCanceledException) when (pollCts.IsCancellationRequested)
                {
                    return;
                }
                catch (DepositApiException apiEx)
                {
                    if (!IsActive || !IsCurrentSession(stamp))
                    {
                        return;
                    }

                    ErrorMessage = DepositErrorMapper.MapApiException(apiEx, isTransactionLookup: true);
                    if (apiEx.StatusCode == HttpStatusCode.TooManyRequests)
                    {
                        _reconcileCooldownUntilUtc = TimeProvider.GetUtcNow().Add(apiEx.RetryAfter ?? TimeSpan.FromSeconds(15));
                        PollingNotice = Text("Deposit_Result_PollingStoppedManualRefresh");
                        return;
                    }

                    if (apiEx.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
                    {
                        PollingNotice = null;
                        return;
                    }

                    // Transient 503/504/5xx: keep current Pending/Unknown status and allow subsequent tick or manual refresh.
                }
                catch (Exception ex) when (ex is TimeoutException or HttpRequestException or IOException or JsonException)
                {
                    if (!IsActive || !IsCurrentSession(stamp))
                    {
                        return;
                    }

                    // Never mark payment as Failed on polling timeout or network interruption.
                    ErrorMessage = DepositErrorMapper.MapException(ex, isTransactionLookup: true);
                }
            }

            if (IsActive && IsCurrentSession(stamp) && Transaction is not null && ParsedStatus.RequiresStatusRefresh())
            {
                // Bounded polling window elapsed while still Pending/Unknown: never treat as failure.
                PollingNotice = Text("Deposit_Result_PollingWindowElapsed");
            }
        }
        finally
        {
            if (ReferenceEquals(_pollingCts, pollCts))
            {
                _pollingCts = null;
                IsPolling = false;
                Interlocked.Exchange(ref _pollingActiveFlag, 0);
            }

            pollCts.Dispose();
        }
    }

    private async Task ApplyTransactionIfFreshAsync(
        DepositTransactionDto incoming,
        long requestSequence,
        (Guid? UserId, long Epoch) stamp,
        bool preserveExistingError = false)
    {
        if (!IsCurrentSession(stamp) || !IsActive)
        {
            return;
        }

        if (incoming.TransactionId != _transactionId)
        {
            return;
        }

        if (stamp.UserId.HasValue && incoming.StudentId != stamp.UserId.Value)
        {
            ErrorMessage = Text("Deposit_Error_AccessDenied");
            return;
        }

        if (!ShouldAcceptIncomingTransaction(Transaction, incoming, requestSequence, _latestAppliedSequence))
        {
            return;
        }

        var appliedSequence = Math.Max(_latestAppliedSequence, requestSequence);
        _latestAppliedSequence = appliedSequence;
        IsAttemptStateAvailable = false;
        Transaction = incoming;
        var isTransientDemoSnapshot =
            (incoming.ParsedStatus is DepositTransactionStatus.Initiating or DepositTransactionStatus.Unknown) &&
            TryKeepActiveDemoQr(incoming);
        if (incoming.ParsedStatus != DepositTransactionStatus.Pending && !isTransientDemoSnapshot)
        {
            ClearPaymentDetails();
        }

        if (!preserveExistingError)
        {
            ErrorMessage = null;
        }

        if (incoming.ParsedStatus.IsTerminal())
        {
            PollingNotice = null;
            _callbackCoordinator.ClearPendingBrowserHandoff(incoming.TransactionId);
        }

        DepositAttemptRecord? refreshed = null;
        string? storageError = null;
        try
        {
            refreshed = await _attemptStore.RefreshTransactionAsync(stamp.UserId!.Value, incoming);
        }
        catch (DepositAttemptStorageException ex)
        {
            storageError = DepositErrorMapper.MapException(ex);
        }

        if (!IsActive || !IsCurrentSession(stamp) || appliedSequence != _latestAppliedSequence ||
            !ReferenceEquals(Transaction, incoming))
        {
            return;
        }

        if (storageError is not null)
        {
            ErrorMessage = storageError;
            return;
        }

        RequiresAmountReconfirmation = refreshed?.AwaitingAmountReconfirmation == true;
        IsAttemptStateAvailable = true;
    }

    internal static bool ShouldAcceptIncomingTransaction(
        DepositTransactionDto? current,
        DepositTransactionDto incoming,
        long incomingSequence,
        long latestAppliedSequence)
    {
        if (current is null)
        {
            return true;
        }

        var currentStatus = current.ParsedStatus;
        var incomingStatus = incoming.ParsedStatus;

        // Monotonic guard: finalized Succeeded/RequiresManualReview can never regress to an earlier state.
        if (currentStatus.IsFinalizedSettlement() && !incomingStatus.IsFinalizedSettlement())
        {
            return false;
        }

        // Monotonic guard: terminal Failed/Expired must never revert to Initiating/Pending/Unknown.
        if (currentStatus.IsTerminal() && !incomingStatus.IsTerminal())
        {
            return false;
        }

        // Older server snapshot must never overwrite a newer server snapshot.
        if (incoming.UpdatedAtUtc < current.UpdatedAtUtc)
        {
            return false;
        }

        // If timestamps are identical and status is identical, reject an out-of-order older response.
        if (incoming.UpdatedAtUtc == current.UpdatedAtUtc &&
            incomingStatus == currentStatus &&
            incomingSequence < latestAppliedSequence)
        {
            return false;
        }

        return true;
    }

    private void ResetTransactionState()
    {
        Transaction = null;
        IsAttemptStateAvailable = false;
        RequiresAmountReconfirmation = false;
        _initialSnapshot = null;
        _latestAppliedSequence = 0;
        _reconcileCooldownUntilUtc = null;
        ErrorMessage = null;
        PollingNotice = null;
    }

    private void StopAllOperations()
    {
        CancelFetch();
        StopPolling();
        LoadPaymentDetailsCommand.Cancel();
        CancelPendingDepositCommand.Cancel();
        ClearPaymentDetails();
    }

    private void CancelFetch()
    {
        var cts = Interlocked.Exchange(ref _fetchCts, null);
        if (cts is null)
        {
            return;
        }

        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        IsLoading = false;
        IsReconciling = false;
    }

    private void StopPolling()
    {
        var cts = Interlocked.Exchange(ref _pollingCts, null);
        if (cts is not null)
        {
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        IsPolling = false;
        Interlocked.Exchange(ref _pollingActiveFlag, 0);
    }

    private static string FormatTimestamp(DateTimeOffset? utcTimestamp)
    {
        if (!utcTimestamp.HasValue)
        {
            return string.Empty;
        }

        var local = utcTimestamp.Value.ToLocalTime();
        return local.ToString("g", LocalizationResourceManager.Instance.CurrentCulture);
    }
}
