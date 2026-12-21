using RoomToRentRadar.Core.Localization;
using RoomToRentRadar.ViewModels.Deposits;

namespace RoomToRentRadar.Views.Deposits;

public partial class DepositPaymentResultPage : ContentPage
{
    private readonly DepositPaymentResultViewModel _viewModel;

    private readonly IDispatcherTimer _paymentDeadlineTimer;
    private bool _confirmingCancellation;

    public DepositPaymentResultPage(DepositPaymentResultViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        BindingContext = _viewModel;
        _paymentDeadlineTimer = Dispatcher.CreateTimer();
        _paymentDeadlineTimer.Interval = TimeSpan.FromSeconds(1);
        _paymentDeadlineTimer.Tick += (_, _) => _viewModel.UpdatePaymentDeadline();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _viewModel.Activate();
        _paymentDeadlineTimer.Start();

        try
        {
            await _viewModel.InitializeAndVerifyCommand.ExecuteAsync(null);
            await _viewModel.LoadPaymentDetailsCommand.ExecuteAsync(null);
        }
        catch
        {
            // ViewModel captures and displays user-safe errors.
        }
    }

    private async void OnCancelDepositClicked(object? sender, EventArgs e)
    {
        if (_confirmingCancellation || !_viewModel.CanCancelDeposit)
        {
            return;
        }

        _confirmingCancellation = true;
        var transactionId = _viewModel.TransactionId;
        try
        {
            var strings = LocalizationResourceManager.Instance;
            var confirmed = await DisplayAlertAsync(
                strings["Deposit_CancelAction"],
                strings["Deposit_CancelConfirmation"],
                strings["Deposit_CancelAction"],
                strings["Deposit_CancelKeep"]);
            if (confirmed && _viewModel.CancelPendingDepositCommand.CanExecute(transactionId))
            {
                await _viewModel.CancelPendingDepositCommand.ExecuteAsync(transactionId);
            }
        }
        finally
        {
            _confirmingCancellation = false;
        }
    }

    protected override void OnDisappearing()
    {
        _paymentDeadlineTimer.Stop();
        _viewModel.Deactivate();
        base.OnDisappearing();
    }
}
