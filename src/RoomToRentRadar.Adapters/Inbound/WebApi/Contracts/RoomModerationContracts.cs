using RoomToRentRadar.Application.DTOs;

namespace RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;

public sealed class GetPendingRoomsRequest
{
    public string? CampusId { get; set; }

    public int Page { get; set; } = 1;

    public int PageSize { get; set; } = 20;

    public string? SortOrder { get; set; } = "asc";

    public GetPendingRoomModerationQuery ToQuery() =>
        new(
            CampusId: CampusId,
            Page: Page,
            PageSize: PageSize,
            SortOrder: SortOrder);
}

public sealed record RejectRoomModerationRequest(string? Reason = null);

public sealed record RemoveReportedListingRequest(
    string? RemovalReason = null,
    string? ReportId = null,
    string? ExpectedReportETag = null);
