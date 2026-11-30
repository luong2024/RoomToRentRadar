using RoomToRentRadar.Models.RoomDetails;

namespace RoomToRentRadar.Services.RoomDetails;

public interface IReportListingDialogService
{
    Task<ReportListingDialogResult?> ShowAsync(
        string roomId,
        string roomTitle,
        CancellationToken cancellationToken = default);
}
