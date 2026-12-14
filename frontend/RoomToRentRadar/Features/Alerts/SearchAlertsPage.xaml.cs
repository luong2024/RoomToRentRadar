namespace RoomToRentRadar.Features.Alerts
{
    /// <summary>
    /// US08 / T08.2: Màn hình cài đặt cảnh báo tin mới và thông báo phòng phù hợp.
    /// </summary>
    public partial class SearchAlertsPage : ContentPage
    {
        private readonly SearchAlertsPageModel _viewModel;

        public SearchAlertsPage(SearchAlertsPageModel viewModel)
        {
            InitializeComponent();
            BindingContext = _viewModel = viewModel;
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();
            await _viewModel.LoadAsync();
        }
    }
}
