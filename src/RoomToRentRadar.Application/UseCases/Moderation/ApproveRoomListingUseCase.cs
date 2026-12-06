using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.Validators;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;
using ListingRoomStatus = RoomToRentRadar.Domain.Enums.RoomStatus;

namespace RoomToRentRadar.Application.UseCases.Moderation;

public sealed class ApproveRoomListingUseCase : IApproveRoomListingUseCase
{
    private readonly IRoomModerationRepository _moderationRepository;
    private readonly IRoomListingCacheInvalidator _cacheInvalidator;
    private readonly IRoomListingRepository? _roomListingRepository;
    private readonly TimeProvider _timeProvider;

    public ApproveRoomListingUseCase(
        IRoomModerationRepository moderationRepository,
        IRoomListingCacheInvalidator cacheInvalidator,
        IRoomListingRepository? roomListingRepository = null,
        TimeProvider? timeProvider = null)
    {
        _moderationRepository = moderationRepository ?? throw new ArgumentNullException(nameof(moderationRepository));
        _cacheInvalidator = cacheInvalidator ?? throw new ArgumentNullException(nameof(cacheInvalidator));
        _roomListingRepository = roomListingRepository;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<RoomModerationDecisionDto> ExecuteAsync(
        ApproveRoomModerationCommand command,
        CancellationToken cancellationToken = default)
    {
        var (roomId, moderatorId) = RoomModerationValidator.ValidateApproveCommand(command);

        var room = await _moderationRepository.GetByIdForModerationAsync(roomId, cancellationToken)
            ?? throw new NotFoundException($"Room '{roomId}' was not found.");

        var moderatedAt = _timeProvider.GetUtcNow();
        room.Approve(moderatorId, moderatedAt);

        await _moderationRepository.SaveModerationAsync(room, cancellationToken);

        await PublishListingProjectionIfEligibleAsync(room, cancellationToken);

        if (!string.IsNullOrWhiteSpace(room.CampusId))
        {
            await _cacheInvalidator.InvalidateCampusAsync(room.CampusId.Trim(), cancellationToken);
        }

        return RoomModerationMapper.ToDecisionDto(room);
    }

    private async Task PublishListingProjectionIfEligibleAsync(Room room, CancellationToken cancellationToken)
    {
        if (_roomListingRepository is null ||
            string.IsNullOrWhiteSpace(room.CampusId) ||
            string.IsNullOrWhiteSpace(room.Title) ||
            string.IsNullOrWhiteSpace(room.Address) ||
            room.Price <= 0m ||
            !double.IsFinite(room.Area) ||
            room.Area <= 0.0 ||
            room.GetLocation() is not { } location)
        {
            return;
        }

        var listing = new RoomListing(
            id: room.Id,
            title: room.Title,
            description: room.Description,
            monthlyRent: new Money(room.Price, "VND"),
            areaSquareMeters: room.Area,
            address: room.Address,
            location: location,
            status: ListingRoomStatus.Available,
            verificationStatus: VerificationStatus.Verified,
            campusId: room.CampusId.Trim(),
            thumbnailUrl: room.ThumbnailUrl ?? room.ImageUrls.FirstOrDefault(),
            createdAtUtc: room.CreatedAt != default ? room.CreatedAt : DateTime.UtcNow,
            landlordId: room.LandlordId,
            moderatedBy: room.ModeratedBy,
            moderatedAt: room.ModeratedAt,
            rejectionReason: null);

        await _roomListingRepository.AddAsync(listing, cancellationToken);
    }
}
