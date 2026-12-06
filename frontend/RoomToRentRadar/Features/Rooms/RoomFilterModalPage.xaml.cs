namespace RoomToRentRadar.Features.Rooms
{
    /// <summary>US05 / T05.2: search + filter screen; all logic lives in <see cref="RoomFilterPageModel"/>.</summary>
    public partial class RoomFilterModalPage : ContentPage
    {
        private readonly RoomFilterPageModel _viewModel;

        public RoomFilterModalPage(RoomFilterPageModel viewModel)
        {
            InitializeComponent();
            BindingContext = _viewModel = viewModel;
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();
            // First search with empty filters (the full Available + Verified list); later visits keep the filters.
            await _viewModel.LoadAsync();
        }
    }
}
