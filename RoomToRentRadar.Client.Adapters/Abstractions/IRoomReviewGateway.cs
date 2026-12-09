using RoomToRentRadar.Ports.Contracts.Requests.Reviews;
using RoomToRentRadar.Ports.Contracts.Responses.Reviews;

namespace RoomToRentRadar.Client.Adapters.Abstractions;

/// <summary>
/// Client gateway for room rating summaries and student reviews (US16 AC1, AC2, AC4).
/// </summary>
public interface IRoomReviewGateway
{
    [ApiOperation("listRoomReviews")]
    Task<RoomReviewsPageDto> ListReviewsAsync(
        string roomId,
        int pageNumber = 1,
        int pageSize = 10,
        CancellationToken ct = default);

    [ApiOperation("createRoomReview")]
    Task<RoomReviewDto> CreateReviewAsync(
        string roomId,
        CreateRoomReviewRequest request,
        CancellationToken ct = default);

    [ApiOperation("updateRoomReview")]
    Task<RoomReviewDto> UpdateReviewAsync(
        string roomId,
        string reviewId,
        string ifMatch,
        UpdateRoomReviewRequest request,
        CancellationToken ct = default);

    [ApiOperation("deleteRoomReview")]
    Task DeleteReviewAsync(
        string roomId,
        string reviewId,
        CancellationToken ct = default);
}
