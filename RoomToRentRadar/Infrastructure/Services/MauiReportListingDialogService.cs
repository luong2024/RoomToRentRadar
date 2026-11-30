using CommunityToolkit.Maui;
using CommunityToolkit.Maui.Extensions;
using Microsoft.Maui.Controls.Shapes;
using RoomToRentRadar.Models.RoomDetails;
using RoomToRentRadar.Services.RoomDetails;
using RoomToRentRadar.ViewModels.RoomDetails;
using RoomToRentRadar.Views.RoomDetails;

namespace RoomToRentRadar.Infrastructure.Services;

public sealed class MauiReportListingDialogService : IReportListingDialogService
{
    public async Task<ReportListingDialogResult?> ShowAsync(
        string roomId,
        string roomTitle,
        CancellationToken cancellationToken = default)
    {
        var currentPage = Shell.Current?.CurrentPage;
        if (currentPage is null)
        {
            return null;
        }

        var availableWidth = currentPage.Width > 0 ? currentPage.Width : 640;
        var availableHeight = currentPage.Height > 0 ? currentPage.Height : 680;
        var popupWidth = Math.Clamp(availableWidth * 0.90, 280, 580);
        var popupMaxHeight = Math.Clamp(availableHeight * 0.86, 300, 620);
        var columnCount = popupWidth >= 460 ? 2 : 1;

        var viewModel = new ReportListingPopupViewModel(roomTitle);
        var popup = new ReportListingPopup(viewModel, popupWidth, popupMaxHeight, columnCount);
        var options = new PopupOptions
        {
            Shape = new RoundRectangle { CornerRadius = new CornerRadius(20) },
            PageOverlayColor = Color.FromArgb("#80000000")
        };

        _ = currentPage.ShowPopupAsync(popup, options, cancellationToken);
        return await popup.WaitForResultAsync();
    }
}
