using RoomToRentRadar.ViewModels.RoomGallery;

namespace RoomToRentRadar.Views.RoomGallery;

public partial class PhotoGalleryViewerPage : ContentPage
{
    public PhotoGalleryViewerPage(PhotoGalleryViewerViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
