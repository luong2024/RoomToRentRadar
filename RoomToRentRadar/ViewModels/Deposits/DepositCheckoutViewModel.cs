using System.Net;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Localization;
using RoomToRentRadar.Models.Deposits;
using RoomToRentRadar.Services.Deposits;
using RoomToRentRadar.Services.RoomDetails;

namespace RoomToRentRadar.ViewModels.Deposits;

/// <summary>
/// Manages the US21 / T21.2 Deposit Checkout screen: read-only room and deposit verification,
/// authoritative Backend amount drift reconfirmation, durable Idempotency-Key management,
/// double-submit prevention, Sandbox URL validation, and safe handoff to Payment Result.
/// </summary>
public sealed partial class DepositCheckoutViewModel : DepositScreenViewModelBase, IQueryAttributable, ISubmissionNavigationGuard
{
    public const string RoomIdQueryKey = DepositNavigationKeys.RoomIdQueryKey;
    public const string FreshAttemptQueryKey = DepositNavigationKeys.FreshAttemptQueryKey;
    public const string InitialTransactionParameter = DepositNavigationKeys.InitialTransactionParameter;
    public const string TriggerReconcileParameter = DepositNavigationKeys.TriggerReconcileParameter;

    private readonly IRoomDetailService _roomDetailService;
    private readonly IDepositPaymentService _depositPaymentService;
    private readonly IDepositAttemptStore _attemptStore;
    private readonly ISandboxPaymentUrlValidator _urlValidator;
    private readonly IPaymentBrowserLauncher _browserLauncher;
    private readonly IDepositPaymentCallbackCoordinator _callbackCoordinator;
    private readonly INavigationService _navigationService;
    private readonly SemaphoreSlim _submitGate = new(1, 1);

    private string? _roomId;
    private bool _freshAttemptRequested;
    private CancellationTokenSource? _loadCts;
    private CancellationTokenSource? _submitCts;
    private DateTimeOffset? _retryCooldownUntilUtc;
    private string? _paymentResultHandoffRoute;

    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(HasSummary),
        nameof(IsRoomEligible),
        nameof(EligibilityWarningMessage),
        nameof(HasEligibilityWarning),
        nameof(MonthlyRentDisplay),
        nameof(DepositAmountDisplay),
        nameof(TotalAmountDisplay),
        nameof(CanConfirmPayment))]
    public partial DepositCheckoutSummary? Summary { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(HasActiveTransactionToResume),
        nameof(HasPendingUnconfirmedAttempt),
        nameof(ActiveAttemptStatusNotice),
        nameof(CanConfirmPayment),
        nameof(CanOpenExistingResult),
        nameof(CanReopenSandboxPayment),
        nameof(ConfirmButtonText))]
    public partial DepositAttemptRecord? ActiveAttempt { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(CanOpenExistingResult),
        nameof(CanReopenSandboxPayment),
        nameof(CanConfirmPayment))]
    public partial DepositTransactionDto? CreatedTransaction { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanConfirmPayment), nameof(ShowContent))]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLoadError), nameof(ShowContent))]
    public partial string? LoadError { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(CanConfirmPayment),
        nameof(CanOpenExistingResult),
        nameof(CanReopenSandboxPayment),
        nameof(ConfirmButtonText))]
    public partial bool IsSubmitting { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSubmissionError))]
    public partial string? SubmissionError { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConfirmButtonText), nameof(CanConfirmPayment))]
    public partial bool IsUncertainCreateState { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(AmountDriftWarningMessage),
        nameof(ConfirmButtonText),
        nameof(CanConfirmPayment),
        nameof(CanReopenSandboxPayment),
        nameof(CanOpenExistingResult),
        nameof(HasActiveTransactionToResume))]
    public partial bool RequiresAmountReconfirmation { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AmountDriftWarningMessage))]
    public partial decimal? PreviousDisplayedAmountVnd { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(HasPendingResultNavigation),
        nameof(CanConfirmPayment),
        nameof(CanOpenExistingResult),
        nameof(CanReopenSandboxPayment))]
    public partial Guid? PendingNavigationTransactionId { get; set; }

    public DepositCheckoutViewModel(
        IRoomDetailService roomDetailService,
        IDepositPaymentService depositPaymentService,
        IDepositAttemptStore attemptStore,
        ISandboxPaymentUrlValidator urlValidator,
        IPaymentBrowserLauncher browserLauncher,
        IDepositPaymentCallbackCoordinator callbackCoordinator,
        INavigationService navigationService,
        IAuthSessionState sessionState,
        TimeProvider? timeProvider = null)
        : base(sessionState, timeProvider)
    {
        _roomDetailService = roomDetailService ?? throw new ArgumentNullException(nameof(roomDetailService));
        _depositPaymentService = depositPaymentService ?? throw new ArgumentNullException(nameof(depositPaymentService));
        _attemptStore = attemptStore ?? throw new ArgumentNullException(nameof(attemptStore));
        _urlValidator = urlValidator ?? throw new ArgumentNullException(nameof(urlValidator));
        _browserLauncher = browserLauncher ?? throw new ArgumentNullException(nameof(browserLauncher));
        _callbackCoordinator = callbackCoordinator ?? throw new ArgumentNullException(nameof(callbackCoordinator));
        _navigationService = navigationService ?? throw new ArgumentNullException(nameof(navigationService));
    }

    public bool HasSummary => Summary is not null;

    public bool HasLoadError => !string.IsNullOrWhiteSpace(LoadError);

    public bool ShowContent => HasSummary && !IsLoading;

    public bool HasSubmissionError => !string.IsNullOrWhiteSpace(SubmissionError);

    public bool IsRoomEligible => Summary?.IsEligibleForCheckout == true;

    public bool HasEligibilityWarning => HasSummary && !IsRoomEligible;

    public bool HasPendingResultNavigation =>
        PendingNavigationTransactionId.HasValue && PendingNavigationTransactionId.Value != Guid.Empty;

    public bool HasActiveTransactionToResume =>
        !RequiresAmountReconfirmation &&
        !HasPendingResultNavigation &&
        ActiveAttempt is { HasTransactionId: true, IsActive: true };

    public bool HasPendingUnconfirmedAttempt =>
        ActiveAttempt is { HasTransactionId: false, IsActive: true };

    public string EligibilityWarningMessage
    {
        get
        {
            if (Summary is null || Summary.IsEligibleForCheckout)
            {
                return string.Empty;
            }

            if (!Summary.IsRoomAvailable)
            {
                return Text("Deposit_Error_RoomNotEligible");
            }

            if (!Summary.HasAvailableCapacity)
            {
                return Text("Deposit_Error_RoomUnavailable");
            }

            if (!Summary.HasPositiveDeposit)
            {
                return Text("Deposit_Error_DepositNotRequired");
            }

            return Text("Deposit_Error_InvalidAmount");
        }
    }

    public string ActiveAttemptStatusNotice
    {
        get
        {
            if (HasActiveTransactionToResume)
            {
                return !string.IsNullOrWhiteSpace(ActiveAttempt?.TransactionCode)
                    ? FormatText("Deposit_Checkout_ExistingTransactionWithCode", ActiveAttempt.TransactionCode)
                    : Text("Deposit_Checkout_ExistingTransactionNotice");
            }

            if (HasPendingUnconfirmedAttempt)
            {
                return Text("Deposit_Checkout_UnconfirmedAttemptNotice");
            }

            return string.Empty;
        }
    }

    public string AmountDriftWarningMessage
    {
        get
        {
            if (!RequiresAmountReconfirmation || Summary?.DepositAmountVnd is not decimal currentAmount)
            {
                return string.Empty;
            }

            var updatedFormatted = DepositCurrencyFormatter.FormatAmount(
                currentAmount,
                Summary.Currency,
                LocalizationResourceManager.Instance.CurrentCulture);

            if (PreviousDisplayedAmountVnd is decimal previousAmount)
            {
                var previousFormatted = DepositCurrencyFormatter.FormatAmount(
                    previousAmount,
                    Summary.Currency,
                    LocalizationResourceManager.Instance.CurrentCulture);
                return FormatText("Deposit_Checkout_AmountChangedDetails", previousFormatted, updatedFormatted);
            }

            return FormatText("Deposit_Checkout_AmountChangedGeneric", updatedFormatted);
        }
    }

    public string MonthlyRentDisplay => Summary is null
        ? string.Empty
        : FormatText(
            "Deposit_Checkout_MonthlyRentValue",
            DepositCurrencyFormatter.FormatAmount(
                Summary.MonthlyRentVnd,
                Summary.Currency,
                LocalizationResourceManager.Instance.CurrentCulture));

    public string DepositAmountDisplay => Summary?.DepositAmountVnd is decimal deposit
        ? DepositCurrencyFormatter.FormatAmount(
            deposit,
            Summary.Currency,
            LocalizationResourceManager.Instance.CurrentCulture)
        : Text("Deposit_Checkout_NotRequired");

    public string TotalAmountDisplay => DepositAmountDisplay;

    public string ConfirmButtonText
    {
        get
        {
            if (IsSubmitting)
            {
                return Text("Deposit_Checkout_Processing");
            }

            if (RequiresAmountReconfirmation)
            {
                return Text("Deposit_Checkout_ConfirmUpdatedAmount");
            }

            if (IsUncertainCreateState || HasPendingUnconfirmedAttempt)
            {
                return Text("Deposit_Checkout_RetrySameAttempt");
            }

            return Text("Deposit_Checkout_ConfirmAndPay");
        }
    }

    public bool CanConfirmPayment
    {
        get
        {
            if (IsLoading || IsSubmitting || !HasSummary || !IsStudentSession)
            {
                return false;
            }

            if (HasActiveTransactionToResume || HasPendingResultNavigation)
            {
                return false;
            }

            if (RequiresAmountReconfirmation)
            {
                return ResolveExistingTransactionId().HasValue;
            }

            return HasPendingUnconfirmedAttempt || IsRoomEligible;
        }
    }

    public bool CanOpenExistingResult =>
        !IsSubmitting && !RequiresAmountReconfirmation && ResolveExistingTransactionId().HasValue;

    public bool CanReopenSandboxPayment =>
        !IsSubmitting &&
        !RequiresAmountReconfirmation &&
        ResolveExistingTransactionId().HasValue &&
        ResolveValidatedPaymentUri() is not null;

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query is null)
        {
            return;
        }

        if (query.TryGetValue(RoomIdQueryKey, out var rawRoomId))
        {
            var decodedRoomId = rawRoomId is string text && !string.IsNullOrWhiteSpace(text)
                ? Uri.UnescapeDataString(text).Trim()
                : null;

            if (!string.Equals(_roomId, decodedRoomId, StringComparison.Ordinal))
            {
                CancelAllOperations();
                ClearSessionState();
                _roomId = decodedRoomId;
            }
        }

        if (query.TryGetValue(FreshAttemptQueryKey, out var rawFresh))
        {
            _freshAttemptRequested = string.Equals(rawFresh?.ToString(), "true", StringComparison.OrdinalIgnoreCase);
        }
    }

    public bool ShouldBlockNavigation(bool isForcedSessionRedirect = false) =>
        !isForcedSessionRedirect && IsSubmitting && IsCurrentSession(ActiveSession);

    bool ISubmissionNavigationGuard.ShouldBlockNavigation(string? targetRoute) =>
        ShouldBlockNavigation() &&
        (_paymentResultHandoffRoute is null ||
         !string.Equals(_paymentResultHandoffRoute, targetRoute, StringComparison.Ordinal));

    [RelayCommand]
    public async Task LoadCheckoutAsync()
    {
        var stamp = ActiveSession;
        if (!IsCurrentSession(stamp))
        {
            LoadError = Text("Deposit_Error_SessionExpired");
            return;
        }

        if (!IsStudentSession)
        {
            LoadError = Text("Deposit_Error_AccessDenied");
            return;
        }

        if (string.IsNullOrWhiteSpace(_roomId))
        {
            LoadError = Text("Deposit_Error_RoomNotFound");
            return;
        }

        CancelLoad();
        var cts = new CancellationTokenSource();
        _loadCts = cts;
        IsLoading = true;
        LoadError = null;

        try
        {
            var room = await _roomDetailService.GetRoomDetailAsync(_roomId, cts.Token);
            if (!ReferenceEquals(_loadCts, cts) || !IsCurrentSession(stamp))
            {
                return;
            }

            if (room is null || string.IsNullOrWhiteSpace(room.Id))
            {
                Summary = null;
                LoadError = Text("Deposit_Error_RoomNotFound");
                return;
            }

            var summary = DepositCheckoutSummary.FromRoomDetail(room, SessionState.CurrentUser);
            var existingAttempt = await _attemptStore.GetActiveAttemptForRoomAsync(stamp.UserId!.Value, summary.RoomId, cts.Token);
            if (!ReferenceEquals(_loadCts, cts) || !IsCurrentSession(stamp))
            {
                return;
            }

            if (_freshAttemptRequested && existingAttempt is not null && !existingAttempt.IsActive)
            {
                await _attemptStore.RemoveAttemptForRoomAsync(stamp.UserId!.Value, summary.RoomId, cts.Token);
                existingAttempt = null;
            }

            _freshAttemptRequested = false;

            if (existingAttempt is { AwaitingAmountReconfirmation: true, DisplayedDepositAmountVnd: decimal verifiedAmount })
            {
                PreviousDisplayedAmountVnd = summary.DepositAmountVnd;
                summary = summary with { DepositAmountVnd = verifiedAmount };
                RequiresAmountReconfirmation = true;
            }

            Summary = summary;
            ActiveAttempt = existingAttempt;

            if (existingAttempt is { HasTransactionId: false, IsActive: true })
            {
                IsUncertainCreateState = true;
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            // Superseded by room change, deactivation, or session change.
        }
        catch (Exception ex)
        {
            if (ReferenceEquals(_loadCts, cts) && IsCurrentSession(stamp))
            {
                LoadError = DepositErrorMapper.MapException(ex, isTransactionLookup: false);
            }
        }
        finally
        {
            if (ReferenceEquals(_loadCts, cts))
            {
                _loadCts = null;
                IsLoading = false;
            }

            cts.Dispose();
        }
    }

    [RelayCommand]
    public async Task ConfirmAndPayAsync()
    {
        if (!_submitGate.Wait(0))
        {
            return;
        }

        CancellationTokenSource? submitCts = null;
        try
        {
            var stamp = ActiveSession;
            if (!IsCurrentSession(stamp))
            {
                SubmissionError = Text("Deposit_Error_SessionExpired");
                return;
            }

            if (!IsStudentSession)
            {
                SubmissionError = Text("Deposit_Error_AccessDenied");
                return;
            }

            if (!CanConfirmPayment || Summary is not { } currentSummary)
            {
                return;
            }

            var now = TimeProvider.GetUtcNow();
            if (_retryCooldownUntilUtc is { } cooldownUntil && now < cooldownUntil)
            {
                var remainingSeconds = Math.Max(1, (int)Math.Ceiling((cooldownUntil - now).TotalSeconds));
                SubmissionError = FormatText("Deposit_Error_RetryAfterCooldown", remainingSeconds);
                return;
            }

            SubmissionError = null;
            IsSubmitting = true;
            submitCts = new CancellationTokenSource();
            _submitCts = submitCts;

            // Case 1: Backend already created the transaction with an updated deposit amount
            // and the student has now explicitly confirmed the updated amount.
            if (RequiresAmountReconfirmation)
            {
                await CompleteReconfirmedTransactionHandoffAsync(stamp, currentSummary, submitCts.Token);
                return;
            }

            // Case 2: Start a new logical attempt or reuse the existing unconfirmed attempt's Idempotency-Key.
            var userId = stamp.UserId!.Value;
            var attempt = ActiveAttempt is { HasTransactionId: false, IsActive: true } existingUnconfirmed
                ? existingUnconfirmed with { UpdatedAtUtc = now }
                : new DepositAttemptRecord(
                    UserId: userId,
                    RoomId: currentSummary.RoomId,
                    IdempotencyKey: Guid.NewGuid().ToString("D"),
                    TransactionId: null,
                    TransactionCode: null,
                    PaymentUrl: null,
                    Status: null,
                    DisplayedDepositAmountVnd: currentSummary.DepositAmountVnd,
                    CreatedAtUtc: now,
                    ExpiresAtUtc: null,
                    UpdatedAtUtc: now);

            // Persist BEFORE calling POST /api/v1/deposits so crash/timeout preserves the exact Idempotency-Key.
            ActiveAttempt = attempt;
            await _attemptStore.SaveAttemptAsync(attempt, submitCts.Token);
            if (submitCts.IsCancellationRequested || !IsCurrentSession(stamp))
            {
                return;
            }

            var createResponse = await _depositPaymentService.CreateDepositTransactionAsync(
                currentSummary.RoomId,
                attempt.IdempotencyKey,
                submitCts.Token);

            if (!ReferenceEquals(_submitCts, submitCts) || !IsCurrentSession(stamp))
            {
                return;
            }

            var transaction = createResponse.Transaction;
            if (transaction.StudentId != userId)
            {
                SubmissionError = Text("Deposit_Error_AccessDenied");
                return;
            }

            if (!transaction.IsSandboxEnvironment)
            {
                SubmissionError = Text("Deposit_Error_PaymentUnavailable");
                return;
            }

            // A retry must respect both the amount on screen and the amount from the original attempt.
            var previousAmount = transaction.AmountVnd != currentSummary.DepositAmountVnd
                ? currentSummary.DepositAmountVnd
                : attempt.DisplayedDepositAmountVnd;
            var amountChanged = transaction.AmountVnd != previousAmount;

            var updatedSummary = currentSummary.WithAuthoritativeTransaction(transaction);
            var updatedAttempt = attempt.WithTransaction(transaction, TimeProvider.GetUtcNow()) with
            {
                AwaitingAmountReconfirmation = amountChanged
            };

            PreviousDisplayedAmountVnd = amountChanged ? previousAmount : null;
            RequiresAmountReconfirmation = amountChanged;
            Summary = updatedSummary;
            CreatedTransaction = transaction;
            ActiveAttempt = updatedAttempt;
            IsUncertainCreateState = false;
            _retryCooldownUntilUtc = null;
            await _attemptStore.SaveAttemptAsync(updatedAttempt, submitCts.Token);

            if (amountChanged || submitCts.IsCancellationRequested || !IsCurrentSession(stamp))
            {
                return;
            }

            await HandOffCreatedTransactionAsync(stamp, transaction, updatedAttempt, createResponse.IsUncertainAccepted, submitCts.Token);
        }
        catch (OperationCanceledException) when (submitCts is not null && submitCts.IsCancellationRequested)
        {
            // Cancelled due to logout, account switch, or deactivation; persisted Idempotency-Key remains safe.
        }
        catch (DepositApiException apiEx)
        {
            await HandleCreateApiExceptionAsync(apiEx);
        }
        catch (DepositAttemptStorageException ex)
        {
            if (IsCurrentSession(ActiveSession))
            {
                SubmissionError = DepositErrorMapper.MapException(ex);
            }
        }
        catch (Exception ex) when (ex is TimeoutException or HttpRequestException or IOException or JsonException)
        {
            if (IsCurrentSession(ActiveSession))
            {
                // Preserve the exact Idempotency-Key so retry replays safely without creating duplicates.
                IsUncertainCreateState = true;
                SubmissionError = DepositErrorMapper.MapException(ex);
            }
        }
        finally
        {
            if (submitCts is not null && ReferenceEquals(_submitCts, submitCts))
            {
                _submitCts = null;
            }

            submitCts?.Dispose();
            IsSubmitting = false;
            _submitGate.Release();
        }
    }

    [RelayCommand]
    public async Task OpenExistingResultAsync()
    {
        var transactionId = ResolveExistingTransactionId();
        if (!CanOpenExistingResult || !transactionId.HasValue || !IsCurrentSession(ActiveSession))
        {
            return;
        }

        SubmissionError = null;
        await NavigateToPaymentResultAsync(transactionId.Value, CreatedTransaction, triggerReconcile: true);
    }

    [RelayCommand]
    public async Task ReopenSandboxPaymentAsync()
    {
        var stamp = ActiveSession;
        if (IsSubmitting || !IsCurrentSession(stamp) || RequiresAmountReconfirmation)
        {
            return;
        }

        var transactionId = ResolveExistingTransactionId();
        var validatedUri = ResolveValidatedPaymentUri();
        if (!transactionId.HasValue || validatedUri is null)
        {
            SubmissionError = Text("Deposit_Error_InvalidPaymentUrl");
            return;
        }

        SubmissionError = null;
        var transactionCode = CreatedTransaction?.TransactionCode ?? ActiveAttempt?.TransactionCode;
        var roomId = CreatedTransaction?.RoomId ?? ActiveAttempt?.RoomId ?? Summary?.RoomId ?? string.Empty;

        if (ActiveAttempt is { } existing)
        {
            var marked = existing with { BrowserLaunched = true, UpdatedAtUtc = TimeProvider.GetUtcNow() };
            try
            {
                await _attemptStore.SaveAttemptAsync(marked);
                ActiveAttempt = marked;
            }
            catch (DepositAttemptStorageException ex)
            {
                SubmissionError = DepositErrorMapper.MapException(ex);
                return;
            }
        }

        if (!IsCurrentSession(stamp) || !CanContinueExistingPayment())
        {
            return;
        }

        _callbackCoordinator.MarkBrowserPaymentLaunched(transactionId.Value, transactionCode, roomId);
        var opened = await _browserLauncher.OpenSandboxPaymentAsync(validatedUri);
        if (!IsCurrentSession(stamp))
        {
            return;
        }

        if (!opened)
        {
            SubmissionError = Text("Deposit_Error_BrowserLaunchFailed");
            return;
        }

        await NavigateToPaymentResultAsync(transactionId.Value, CreatedTransaction, triggerReconcile: true);
    }

    [RelayCommand]
    public async Task GoBackAsync()
    {
        if (ShouldBlockNavigation())
        {
            return;
        }

        try
        {
            await _navigationService.GoToAsync("..");
        }
        catch
        {
            SubmissionError = Text("Deposit_Error_NavigationFailed");
        }
    }

    protected override void OnDeactivated()
    {
        CancelLoad();
        CancelSubmit();
        base.OnDeactivated();
    }

    protected override void ClearSessionState()
    {
        CancelAllOperations();
        Summary = null;
        ActiveAttempt = null;
        CreatedTransaction = null;
        LoadError = null;
        SubmissionError = null;
        IsUncertainCreateState = false;
        RequiresAmountReconfirmation = false;
        PreviousDisplayedAmountVnd = null;
        PendingNavigationTransactionId = null;
        _retryCooldownUntilUtc = null;
        base.ClearSessionState();
    }

    protected override void OnLocalizationUpdated()
    {
        OnPropertyChanged(nameof(EligibilityWarningMessage));
        OnPropertyChanged(nameof(ActiveAttemptStatusNotice));
        OnPropertyChanged(nameof(AmountDriftWarningMessage));
        OnPropertyChanged(nameof(MonthlyRentDisplay));
        OnPropertyChanged(nameof(DepositAmountDisplay));
        OnPropertyChanged(nameof(TotalAmountDisplay));
        OnPropertyChanged(nameof(ConfirmButtonText));
    }

    private async Task CompleteReconfirmedTransactionHandoffAsync(
        (Guid? UserId, long Epoch) stamp,
        DepositCheckoutSummary currentSummary,
        CancellationToken cancellationToken)
    {
        var transactionId = ResolveExistingTransactionId();
        if (!transactionId.HasValue || ActiveAttempt is not { } attempt)
        {
            return;
        }

        var cleared = attempt with
        {
            AwaitingAmountReconfirmation = false,
            UpdatedAtUtc = TimeProvider.GetUtcNow()
        };
        await _attemptStore.SaveAttemptAsync(cleared, cancellationToken);
        if (cancellationToken.IsCancellationRequested || !IsCurrentSession(stamp))
        {
            return;
        }

        ActiveAttempt = cleared;
        RequiresAmountReconfirmation = false;
        PreviousDisplayedAmountVnd = null;

        if (CreatedTransaction is { } tx)
        {
            await HandOffCreatedTransactionAsync(
                stamp,
                tx,
                ActiveAttempt,
                isUncertainAccepted: tx.ParsedStatus == DepositTransactionStatus.Unknown,
                cancellationToken);
            return;
        }

        var validatedUri = ResolveValidatedPaymentUri();
        if (validatedUri is not null)
        {
            var txCode = ActiveAttempt?.TransactionCode;
            if (ActiveAttempt is { } existing)
            {
                var marked = existing with { BrowserLaunched = true, UpdatedAtUtc = TimeProvider.GetUtcNow() };
                ActiveAttempt = marked;
                await _attemptStore.SaveAttemptAsync(marked, cancellationToken);
            }

            if (cancellationToken.IsCancellationRequested || !IsCurrentSession(stamp))
            {
                return;
            }

            if (!CanContinueExistingPayment())
            {
                await NavigateToPaymentResultAsync(transactionId.Value, null, triggerReconcile: true);
                return;
            }

            _callbackCoordinator.MarkBrowserPaymentLaunched(transactionId.Value, txCode, currentSummary.RoomId);
            var opened = await _browserLauncher.OpenSandboxPaymentAsync(validatedUri, cancellationToken);
            if (!IsCurrentSession(stamp))
            {
                return;
            }

            if (!opened)
            {
                PendingNavigationTransactionId = transactionId.Value;
                SubmissionError = Text("Deposit_Error_BrowserLaunchFailed");
                return;
            }
        }

        await NavigateToPaymentResultAsync(transactionId.Value, null, triggerReconcile: true);
    }

    private async Task HandOffCreatedTransactionAsync(
        (Guid? UserId, long Epoch) stamp,
        DepositTransactionDto transaction,
        DepositAttemptRecord? attempt,
        bool isUncertainAccepted,
        CancellationToken cancellationToken)
    {
        // A transaction without a payable session can still be inspected in Payment Result.
        if (isUncertainAccepted ||
            !transaction.ParsedStatus.CanContinuePayment(transaction.ExpiresAtUtc, TimeProvider.GetUtcNow()) ||
            string.IsNullOrWhiteSpace(transaction.PaymentUrl))
        {
            await NavigateToPaymentResultAsync(transaction.TransactionId, transaction, triggerReconcile: true);
            return;
        }

        if (!_urlValidator.TryValidate(transaction.PaymentUrl, out var validatedUri, out _) || validatedUri is null)
        {
            PendingNavigationTransactionId = transaction.TransactionId;
            SubmissionError = Text("Deposit_Error_InvalidPaymentUrl");
            return;
        }

        if (attempt is not null)
        {
            var launchedAttempt = attempt with
            {
                BrowserLaunched = true,
                UpdatedAtUtc = TimeProvider.GetUtcNow()
            };
            ActiveAttempt = launchedAttempt;
            await _attemptStore.SaveAttemptAsync(launchedAttempt, cancellationToken);
        }

        if (cancellationToken.IsCancellationRequested || !IsCurrentSession(stamp))
        {
            return;
        }

        if (!CanContinueExistingPayment())
        {
            await NavigateToPaymentResultAsync(transaction.TransactionId, transaction, triggerReconcile: true);
            return;
        }

        _callbackCoordinator.MarkBrowserPaymentLaunched(transaction.TransactionId, transaction.TransactionCode, transaction.RoomId);
        var opened = await _browserLauncher.OpenSandboxPaymentAsync(validatedUri, cancellationToken);
        if (!IsCurrentSession(stamp))
        {
            return;
        }

        if (!opened)
        {
            PendingNavigationTransactionId = transaction.TransactionId;
            SubmissionError = Text("Deposit_Error_BrowserLaunchFailed");
            return;
        }

        await NavigateToPaymentResultAsync(transaction.TransactionId, transaction, triggerReconcile: true);
    }

    private async Task NavigateToPaymentResultAsync(
        Guid transactionId,
        DepositTransactionDto? initialTransaction,
        bool triggerReconcile)
    {
        var route = $"../{AppRoutes.DepositPaymentResult}?{DepositNavigationKeys.TransactionIdQueryKey}={transactionId:D}";
        var parameters = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            [TriggerReconcileParameter] = triggerReconcile
        };

        if (initialTransaction is not null)
        {
            parameters[InitialTransactionParameter] = initialTransaction;
        }

        _paymentResultHandoffRoute = route;
        try
        {
            await _navigationService.GoToAsync(route, parameters);
            PendingNavigationTransactionId = null;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            // Transaction was already created safely; keep its reference so student can reopen Payment Result
            // without ever spawning a duplicate transaction.
            PendingNavigationTransactionId = transactionId;
            SubmissionError = Text("Deposit_Error_NavigationFailed");
        }
        finally
        {
            _paymentResultHandoffRoute = null;
        }
    }

    private async Task HandleCreateApiExceptionAsync(DepositApiException apiEx)
    {
        var stamp = ActiveSession;
        if (!IsCurrentSession(stamp))
        {
            return;
        }

        SubmissionError = DepositErrorMapper.MapApiException(apiEx, isTransactionLookup: false);

        if (apiEx.StatusCode == HttpStatusCode.TooManyRequests)
        {
            _retryCooldownUntilUtc = TimeProvider.GetUtcNow().Add(apiEx.RetryAfter ?? TimeSpan.FromSeconds(15));
            IsUncertainCreateState = ActiveAttempt is { HasTransactionId: false };
            return;
        }

        if (apiEx.StatusCode == HttpStatusCode.Conflict &&
            string.Equals(apiEx.ErrorCode, "request_in_progress", StringComparison.OrdinalIgnoreCase))
        {
            _retryCooldownUntilUtc = TimeProvider.GetUtcNow().Add(apiEx.RetryAfter ?? TimeSpan.FromSeconds(5));
            IsUncertainCreateState = true;
            return;
        }

        if (DepositErrorMapper.IsDefinitivePreCreationRejection(apiEx))
        {
            // Backend definitively rejected the request before creating a new transaction for this key.
            if (ActiveAttempt is { HasTransactionId: false } uncreated && stamp.UserId.HasValue)
            {
                try
                {
                    await _attemptStore.RemoveAttemptForRoomAsync(stamp.UserId.Value, uncreated.RoomId);
                    ActiveAttempt = null;
                }
                catch (DepositAttemptStorageException ex)
                {
                    SubmissionError = DepositErrorMapper.MapException(ex);
                    return;
                }
            }

            IsUncertainCreateState = false;
            return;
        }

        if (apiEx.StatusCode is { } statusCode && (int)statusCode >= 500)
        {
            // 5xx response leaves creation outcome uncertain; preserve the exact Idempotency-Key.
            IsUncertainCreateState = true;
        }
    }

    private Guid? ResolveExistingTransactionId()
    {
        if (PendingNavigationTransactionId is { } pendingId && pendingId != Guid.Empty)
        {
            return pendingId;
        }

        if (CreatedTransaction is { } tx && tx.TransactionId != Guid.Empty)
        {
            return tx.TransactionId;
        }

        if (ActiveAttempt is { HasTransactionId: true } attempt)
        {
            return attempt.TransactionId;
        }

        return null;
    }

    private bool CanContinueExistingPayment()
    {
        var now = TimeProvider.GetUtcNow();
        return CreatedTransaction is { } transaction
            ? transaction.ParsedStatus.CanContinuePayment(transaction.ExpiresAtUtc, now)
            : (ActiveAttempt?.ParsedStatus ?? DepositTransactionStatus.Unrecognized).CanContinuePayment(ActiveAttempt?.ExpiresAtUtc, now);
    }

    private Uri? ResolveValidatedPaymentUri()
    {
        if (!CanContinueExistingPayment())
        {
            return null;
        }

        var rawUrl = CreatedTransaction is { } transaction ? transaction.PaymentUrl : ActiveAttempt?.PaymentUrl;
        return _urlValidator.TryValidate(rawUrl, out var validatedUri, out _) ? validatedUri : null;
    }

    private void CancelAllOperations()
    {
        CancelLoad();
        CancelSubmit();
    }

    private void CancelLoad()
    {
        var cts = Interlocked.Exchange(ref _loadCts, null);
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
    }

    private void CancelSubmit()
    {
        var cts = Interlocked.Exchange(ref _submitCts, null);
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
    }
}
