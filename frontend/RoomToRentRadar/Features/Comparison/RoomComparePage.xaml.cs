namespace RoomToRentRadar.Features.Comparison
{
    public partial class RoomComparePage : ContentPage
    {
        private readonly RoomComparePageModel _viewModel;

        public RoomComparePage(RoomComparePageModel viewModel)
        {
            InitializeComponent();
            BindingContext = _viewModel = viewModel;
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();
            await _viewModel.LoadAsync();
        }

        /// <summary>
        /// US11 AC3: Captures the comparison matrix as a PNG image and opens the OS share sheet.
        /// </summary>
        private async void OnShareAsImageClicked(object? sender, EventArgs e)
        {
            if (!_viewModel.HasRooms)
            {
                await DisplayAlertAsync("So sánh phòng", "Vui lòng chọn ít nhất 1 phòng trước khi chia sẻ.", "Đóng");
                return;
            }

            var screenshot = await ComparisonTableContainer.CaptureAsync();
            if (screenshot is null)
            {
                await DisplayAlertAsync("So sánh phòng", "Không thể chụp bảng so sánh trên thiết bị này.", "Đóng");
                return;
            }

            var filePath = Path.Combine(FileSystem.CacheDirectory, $"room-compare-{DateTime.UtcNow:yyyyMMddHHmmss}.png");
            await using (var stream = await screenshot.OpenReadAsync(ScreenshotFormat.Png))
            await using (var fileStream = File.Create(filePath))
            {
                await stream.CopyToAsync(fileStream);
            }

            await Share.Default.RequestAsync(new ShareFileRequest
            {
                Title = "Bảng so sánh phòng trọ ICTU",
                File = new ShareFile(filePath)
            });
        }
    }
}
