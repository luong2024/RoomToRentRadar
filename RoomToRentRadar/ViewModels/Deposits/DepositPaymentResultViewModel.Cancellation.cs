using System.Net;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Models.Deposits;

namespace RoomToRentRadar.ViewModels.Deposits;

public sealed partial class DepositPaymentResultViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy), nameof(CanCancelDeposit), nameof(ShowPaymentOptions),
        nameof(ShowContinuePaymentButton), nameof(CanRefresh), nameof(ShowRefreshButton),
        nameof(ShowConfirmUpdatedAmountButton), nameof(ShowRetryNewDepositButton))]
    public partial bool IsCancelling { get; private set; }

    public bool CanCancelDeposit =>
        !IsBusy && IsStudentSession &&
        Transaction is { IsSandboxEnvironment: true } transaction &&
        transaction.ParsedStatus.CanContinuePayment(transaction.ExpiresAtUtc, TimeProvider.GetUtcNow());

    [RelayCommand]
    public async Task CancelPendingDepositAsync(Guid transactionId, CancellationToken cancellationToken)
    {
        var stamp = ActiveSession;
        if (!CanCancelDeposit || !IsActive || !IsCurrentSession(stamp) ||
            Transaction is not { } snapshot || snapshot.TransactionId != transactionId)
        {
            return;
        }

        IsCancelling = true;
        StopPolling();
        LoadPaymentDetailsCommand.Cancel();
        ErrorMessage = null;

        bool IsCurrentCancellation() => IsActive && !cancellationToken.IsCancellationRequested &&
            IsCurrentSession(stamp) && TransactionId == transactionId;

        try
        {
            var sequence = Interlocked.Increment(ref _requestSequence);
            var cancelled = await _depositPaymentService.CancelDepositAsync(transactionId, cancellationToken);
            if (!IsCurrentCancellation())
            {
                return;
            }

            if (cancelled.TransactionId != transactionId || !cancelled.IsConfirmedCancelled)
            {
                await VerifyWithBackendAsync(preferReconcile: false, startPollingAfter: true);
                if (IsCurrentCancellation() && ParsedStatus == DepositTransactionStatus.Pending)
                {
                    ErrorMessage ??= Text("Deposit_CancelUnavailable");
                }
                return;
            }

            var confirmed = snapshot with
            {
                Status = cancelled.Status,
                FailureCode = cancelled.FailureCode,
                PaymentUrl = null
            };
            await ApplyTransactionIfFreshAsync(confirmed, sequence, stamp);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException or JsonException)
        {
            if (!IsCurrentCancellation())
            {
                return;
            }

            if (ex is not DepositApiException apiException ||
                apiException.StatusCode is HttpStatusCode.Conflict or >= HttpStatusCode.InternalServerError)
            {
                await VerifyWithBackendAsync(preferReconcile: false, startPollingAfter: true);
                if (IsCurrentCancellation() && ParsedStatus.RequiresStatusRefresh())
                {
                    ErrorMessage ??= Text("Deposit_CancelUnavailable");
                }
            }
            else
            {
                ErrorMessage = DepositErrorMapper.MapException(ex, isTransactionLookup: true);
            }
        }
        finally
        {
            IsCancelling = false;
        }
    }
}
