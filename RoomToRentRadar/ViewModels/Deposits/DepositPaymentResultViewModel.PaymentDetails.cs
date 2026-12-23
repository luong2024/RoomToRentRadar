using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Models.Deposits;

namespace RoomToRentRadar.ViewModels.Deposits;

public sealed partial class DepositPaymentResultViewModel
{
    private bool TryKeepActiveDemoQr(DepositTransactionDto transaction)
    {
        if (!string.Equals(transaction.Provider, "Demo", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(transaction.Environment, DepositTransactionDto.SandboxEnvironmentValue,
                StringComparison.OrdinalIgnoreCase) ||
            transaction.ExpiresAtUtc <= TimeProvider.GetUtcNow())
        {
            return false;
        }

        PaymentQrPayload = $"https://demo.invalid/deposits/{transaction.TransactionId:D}";
        PaymentDetailsError = null;
        return true;
    }

    [ObservableProperty]
    public partial string? PaymentQrPayload { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSimulatedBankDetails))]
    public partial SandboxBankDetailsDto? SimulatedBankDetails { get; private set; }

    [ObservableProperty]
    public partial string? PaymentDetailsError { get; private set; }

    public bool ShowSimulatedBankDetails => SimulatedBankDetails is not null;

    [RelayCommand]
    public async Task LoadPaymentDetailsAsync(CancellationToken cancellationToken)
    {
        if (!IsActive || !ShowPaymentOptions || Transaction is not { } transaction)
        {
            return;
        }

        var stamp = ActiveSession;
        PaymentDetailsError = null;
        var demoMarker = $"https://demo.invalid/deposits/{transaction.TransactionId:D}";
        var isActiveDemoTransaction = TryKeepActiveDemoQr(transaction);

        // A Development Demo QR is derived from the transaction already returned by the create
        // endpoint. It must remain visible when Cosmos is temporarily unavailable while loading
        // the optional payment-details projection. Status refresh still remains server-backed.
        if (isActiveDemoTransaction)
        {
            PaymentQrPayload = demoMarker;
        }

        try
        {
            var details = await _depositPaymentService.GetPaymentDetailsAsync(transaction.TransactionId, cancellationToken);
            if (cancellationToken.IsCancellationRequested || !IsCurrentSession(stamp) ||
                !IsActive || !ShowPaymentOptions || TransactionId != transaction.TransactionId)
            {
                return;
            }

            if (details.TransactionId != transaction.TransactionId ||
                details.AmountVnd != transaction.AmountVnd ||
                !string.Equals(details.Currency, transaction.Currency, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(details.Environment, DepositTransactionDto.SandboxEnvironmentValue, StringComparison.OrdinalIgnoreCase) ||
                details.ExpiresAtUtc <= TimeProvider.GetUtcNow())
            {
                ClearPaymentDetails();
                PaymentDetailsError = Text("Deposit_PaymentOptionsUnavailable");
                return;
            }

            PaymentQrPayload = isActiveDemoTransaction
                ? (details.PaymentQrPayload == demoMarker ? demoMarker : null)
                : _urlValidator.TryValidate(details.PaymentQrPayload, out var qrUri, out _)
                ? qrUri!.OriginalString
                : null;
            SimulatedBankDetails = details.BankDetails is { IsSimulated: true } bank ? bank : null;
            if (PaymentQrPayload is null && SimulatedBankDetails is null && !ShowContinuePaymentButton)
            {
                PaymentDetailsError = Text("Deposit_PaymentOptionsUnavailable");
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException or JsonException)
        {
            if (!cancellationToken.IsCancellationRequested && IsActive &&
                IsCurrentSession(stamp) && TransactionId == transaction.TransactionId)
            {
                if (isActiveDemoTransaction)
                {
                    PaymentQrPayload = demoMarker;
                    SimulatedBankDetails = null;
                    PaymentDetailsError = null;
                }
                else
                {
                    ClearPaymentDetails();
                    PaymentDetailsError = Text("Deposit_PaymentOptionsUnavailable");
                }
            }
        }
    }

    public void UpdatePaymentDeadline()
    {
        if (Transaction is { } transaction && transaction.ExpiresAtUtc <= TimeProvider.GetUtcNow())
        {
            ClearPaymentDetails();
            OnPropertyChanged(nameof(ShowPaymentOptions));
            OnPropertyChanged(nameof(ShowContinuePaymentButton));
            OnPropertyChanged(nameof(CanCancelDeposit));
        }
    }

    private void ClearPaymentDetails()
    {
        PaymentQrPayload = null;
        SimulatedBankDetails = null;
        PaymentDetailsError = null;
    }
}
