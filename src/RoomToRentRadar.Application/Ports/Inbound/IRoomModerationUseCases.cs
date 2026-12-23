using RoomToRentRadar.Application.DTOs;

namespace RoomToRentRadar.Application.Ports.Inbound;

public interface IGetPendingRoomListingsUseCase
{
    Task<PagedResult<PendingRoomModerationDto>> ExecuteAsync(
        GetPendingRoomModerationQuery query,
        CancellationToken cancellationToken = default);
}

public interface IApproveRoomListingUseCase
{
    Task<RoomModerationDecisionDto> ExecuteAsync(
        ApproveRoomModerationCommand command,
        CancellationToken cancellationToken = default);
}

public interface IRejectRoomListingUseCase
{
    Task<RoomModerationDecisionDto> ExecuteAsync(
        RejectRoomModerationCommand command,
        CancellationToken cancellationToken = default);
}

public interface IRemoveReportedListingUseCase
{
    Task<RemoveReportedListingResultDto> ExecuteAsync(
        RemoveReportedListingCommand command,
        CancellationToken cancellationToken = default);
}

public interface IGetAdminRoomDetailUseCase
{
    Task<AdminRoomDetailDto> ExecuteAsync(
        string roomId,
        CancellationToken cancellationToken = default);
}
