namespace RoomToRentRadar.Features.Rooms
{
    public partial class PhotoGallery360Page : ContentPage
    {
        private readonly PhotoGallery360PageModel _viewModel;

        public PhotoGallery360Page(PhotoGallery360PageModel viewModel)
        {
            InitializeComponent();
            BindingContext = _viewModel = viewModel;

            _viewModel.PropertyChanged += (sender, e) =>
            {
                if (e.PropertyName == nameof(PhotoGallery360PageModel.PanoramaHtmlContent) ||
                    e.PropertyName == nameof(PhotoGallery360PageModel.SelectedTab))
                {
                    UpdatePanoramaView();
                }
                else if (e.PropertyName == nameof(PhotoGallery360PageModel.CurrentPhotoIndex))
                {
                    SyncCarousel();
                }
            };
        }

        protected override void OnAppearing()
        {
            base.OnAppearing();
            UpdatePanoramaView();
        }

        /// <summary>
        /// The previous/next arrows change CurrentPhotoIndex in the PageModel; on Android the Position binding alone
        /// does not scroll the CarouselView, so scroll it here (swipes already update the index through the binding).
        /// </summary>
        private void SyncCarousel()
        {
            int index = _viewModel.CurrentPhotoIndex;
            if (index >= 0 && index < _viewModel.Photos.Count)
            {
                PhotoCarousel.ScrollTo(index, position: ScrollToPosition.Center, animate: false);
            }
        }

        private void UpdatePanoramaView()
        {
            if (_viewModel.Is360TabSelected && !string.IsNullOrWhiteSpace(_viewModel.PanoramaHtmlContent))
            {
                PanoramaWebView.Source = new HtmlWebViewSource
                {
                    Html = _viewModel.PanoramaHtmlContent
                };
            }
        }
    }
}
