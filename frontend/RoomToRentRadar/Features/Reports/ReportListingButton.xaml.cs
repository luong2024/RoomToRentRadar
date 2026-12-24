using System.Globalization;

namespace RoomToRentRadar.Features.Reports
{
    /// <summary>Opens the report dialog (route "report-listing") for the room it is bound to.</summary>
    public partial class ReportListingButton : ContentView
    {
        public static readonly BindableProperty RoomProperty =
            BindableProperty.Create(nameof(Room), typeof(RoomListing), typeof(ReportListingButton));

        public ReportListingButton()
        {
            InitializeComponent();
        }

        public RoomListing? Room
        {
            get => (RoomListing?)GetValue(RoomProperty);
            set => SetValue(RoomProperty, value);
        }

        private async void OnReportClicked(object? sender, EventArgs e)
        {
            if (Room is not { Id: > 0 } room)
            {
                return;
            }

            try
            {
                await Shell.Current.GoToAsync(string.Create(CultureInfo.InvariantCulture,
                    $"{Constants.Routes.ReportListing}?roomId={room.Id}"));
            }
            catch (Exception)
            {
                await Shell.Current.DisplayAlertAsync("Báo cáo tin đăng", "Không mở được hộp thoại báo cáo, hãy thử lại.", "Đóng");
            }
        }
    }
}
