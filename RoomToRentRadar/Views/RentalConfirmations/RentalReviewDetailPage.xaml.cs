using RoomToRentRadar.ViewModels.RentalConfirmations;

namespace RoomToRentRadar.Views.RentalConfirmations;

public partial class RentalReviewDetailPage : ContentPage
{
    private readonly RentalReviewDetailViewModel _viewModel;
    private Point? _panOrigin;

    public RentalReviewDetailPage(RentalReviewDetailViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
        ContractPageImage.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(Image.Source))
            {
                _panOrigin = null;
                SetContractTransform(1, 0, 0);
            }
        };
        ContractViewport.SizeChanged += (_, _) => SetContractTransform(
            ContractPageImage.Scale, ContractPageImage.TranslationX, ContractPageImage.TranslationY);
    }

    private void OnContractPinch(object? sender, PinchGestureUpdatedEventArgs args)
    {
        if (args.Status == GestureStatus.Started)
            _panOrigin = null;
        if (args.Status != GestureStatus.Running)
            return;

        var previous = ContractPageImage.Scale;
        var zoom = Math.Clamp(previous * args.Scale, 1, 5);
        var ratio = zoom / previous;
        var focusX = (args.ScaleOrigin.X - 0.5) * ContractViewport.Width;
        var focusY = (args.ScaleOrigin.Y - 0.5) * ContractViewport.Height;
        SetContractTransform(zoom,
            focusX + (ContractPageImage.TranslationX - focusX) * ratio,
            focusY + (ContractPageImage.TranslationY - focusY) * ratio);
    }

    private void OnContractPan(object? sender, PanUpdatedEventArgs args)
    {
        switch (args.StatusType)
        {
            case GestureStatus.Started:
                _panOrigin = new Point(ContractPageImage.TranslationX, ContractPageImage.TranslationY);
                break;
            case GestureStatus.Running when _panOrigin is { } origin:
                SetContractTransform(ContractPageImage.Scale, origin.X + args.TotalX, origin.Y + args.TotalY);
                break;
            case GestureStatus.Completed:
            case GestureStatus.Canceled:
                _panOrigin = null;
                break;
        }
    }

    private void SetContractTransform(double scale, double x, double y)
    {
        var maxX = Math.Max(0, ContractViewport.Width * (scale - 1) / 2);
        var maxY = Math.Max(0, ContractViewport.Height * (scale - 1) / 2);
        ContractPageImage.Scale = scale;
        ContractPageImage.TranslationX = Math.Clamp(x, -maxX, maxX);
        ContractPageImage.TranslationY = Math.Clamp(y, -maxY, maxY);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _viewModel.Activate();
        await _viewModel.RefreshCommand.ExecuteAsync(null);
    }

    protected override void OnDisappearing()
    {
        _viewModel.Deactivate();
        base.OnDisappearing();
    }
}
