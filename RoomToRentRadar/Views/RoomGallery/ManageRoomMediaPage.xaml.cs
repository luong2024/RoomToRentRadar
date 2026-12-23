using RoomToRentRadar.ViewModels.RoomGallery;

namespace RoomToRentRadar.Views.RoomGallery;

public partial class ManageRoomMediaPage : ContentPage
{
    public ManageRoomMediaPage(ManageRoomMediaViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
    }
}
