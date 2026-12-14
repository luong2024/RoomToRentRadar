namespace RoomToRentRadar.Features.Rooms
{
    public partial class RoomListPage : ContentPage
    {
        private readonly RoomListPageModel _viewModel;

        public RoomListPage(RoomListPageModel viewModel)
        {
            InitializeComponent();
            BindingContext = _viewModel = viewModel;
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();
            if (_viewModel.Rooms.Count == 0)
            {
                await _viewModel.LoadRoomsAsync();
            }
            else
            {
                // US07 / T07.2: back from favorites, room detail or login → hearts follow the latest favorites.
                await _viewModel.RefreshFavoriteMarksAsync();
            }
        }
    }
}
