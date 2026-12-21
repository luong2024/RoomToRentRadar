using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;

namespace RoomToRentRadar.Application.UseCases.Moderation;

/// <summary>
/// Admin-only read use case that retrieves full room listing details regardless of
/// moderation/publication visibility (Pending, Unpublished, Rejected, Removed, Published).
/// </summary>
public sealed class GetAdminRoomDetailUseCase : IGetAdminRoomDetailUseCase
{
    private readonly IRoomModerationRepository _moderationRepository;
    private readonly IUserReader? _userReader;
    private readonly IUserProfileRepository? _userProfileRepository;

    public GetAdminRoomDetailUseCase(
        IRoomModerationRepository moderationRepository,
        IUserReader? userReader = null,
        IUserProfileRepository? userProfileRepository = null)
    {
        _moderationRepository = moderationRepository ?? throw new ArgumentNullException(nameof(moderationRepository));
        _userReader = userReader;
        _userProfileRepository = userProfileRepository;
    }

    public async Task<AdminRoomDetailDto> ExecuteAsync(
        string roomId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            throw new RequestValidationException("id", "Room identifier is required.");
        }

        var trimmedRoomId = roomId.Trim();
        var room = await _moderationRepository.GetByIdForModerationAsync(trimmedRoomId, cancellationToken)
            ?? throw new NotFoundException($"Room '{trimmedRoomId}' was not found.");

        LandlordModerationSnapshot? landlord = null;
        if (room.LandlordId is { } landlordId && landlordId != Guid.Empty &&
            (_userReader is not null || _userProfileRepository is not null))
        {
            var user = _userReader is not null
                ? await _userReader.GetByIdAsync(landlordId, cancellationToken)
                : null;
            var profile = _userProfileRepository is not null
                ? await _userProfileRepository.GetByUserIdAsync(landlordId, cancellationToken)
                : null;

            landlord = new LandlordModerationSnapshot(
                FullName: profile?.FullName,
                Email: user?.Email.Value,
                PhoneNumber: profile?.PhoneNumber?.Value);
        }

        return RoomModerationMapper.ToAdminDetailDto(room, landlord);
    }
}
