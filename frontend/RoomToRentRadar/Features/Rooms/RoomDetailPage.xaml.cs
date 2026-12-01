namespace RoomToRentRadar.Features.Rooms
{
    /// <summary>US03 / T03.2: room detail screen. Data and commands live in <see cref="RoomDetailPageModel"/>.</summary>
    public partial class RoomDetailPage : ContentPage
    {
        private readonly RoomDetailPageModel _viewModel;

        public RoomDetailPage(RoomDetailPageModel viewModel)
        {
            InitializeComponent();
            BindingContext = _viewModel = viewModel;
        }

        // Reload on every appearance: after signing in (AC4) the API returns the unmasked phone.
        protected override async void OnAppearing()
        {
            base.OnAppearing();
            await _viewModel.LoadRoomAsync();
        }
    }
}
