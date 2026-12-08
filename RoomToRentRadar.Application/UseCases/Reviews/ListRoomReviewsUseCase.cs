using RoomToRentRadar.Application.UseCases.Rooms;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Reviews;
using RoomToRentRadar.Ports.Contracts.Responses.Reviews;
using RoomToRentRadar.Ports.Inbound.UseCases.Reviews;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Reviews;

/// <summary>
/// Lists a room's aggregated rating summary and paginated reviews newest-first (US16 AC2).
/// </summary>
public sealed class ListRoomReviewsUseCase : IListRoomReviewsUseCase
{
    private readonly IRoomRepository _roomRepository;
    private readonly IRoomReviewRepository _reviewRepository;
    private readonly ICurrentUserContextPort _currentUserContext;

    public ListRoomReviewsUseCase(
        IRoomRepository roomRepository,
        IRoomReviewRepository reviewRepository,
        ICurrentUserContextPort currentUserContext)
    {
        _roomRepository = roomRepository ?? throw new ArgumentNullException(nameof(roomRepository));
        _reviewRepository = reviewRepository ?? throw new ArgumentNullException(nameof(reviewRepository));
        _currentUserContext = currentUserContext ?? throw new ArgumentNullException(nameof(currentUserContext));
    }

    public async Task<RoomReviewsPageDto> ExecuteAsync(
        ListRoomReviewsQuery query,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (string.IsNullOrWhiteSpace(query.RoomId))
        {
            throw new EntityNotFoundException(ProblemCodes.RoomNotFound, "Room ID is required.");
        }

        var normalizedRoomId = query.RoomId.Trim();
        var room = await _roomRepository.GetByIdAsync(normalizedRoomId, ct).ConfigureAwait(false);
        if (room is null)
        {
            throw new EntityNotFoundException(ProblemCodes.RoomNotFound, $"Room '{normalizedRoomId}' was not found.");
        }

        RoomQueryHelper.EnsureViewable(room, normalizedRoomId, _currentUserContext);

        var page = PageRequest.Normalize(query.PageNumber, query.PageSize, ListRoomReviewsQuery.MaxPageSize);
        var summary = await _reviewRepository.GetSummaryByRoomIdAsync(room.Id, ct).ConfigureAwait(false);
        var rows = await _reviewRepository
            .ListByRoomAsync(room.Id, page.PageNumber, page.PageSize, ct)
            .ConfigureAwait(false);

        return new RoomReviewsPageDto(
            Summary: RoomReviewMapper.ToSummaryDto(summary),
            Reviews: RoomReviewMapper.ToPagedDto(rows));
    }
}
