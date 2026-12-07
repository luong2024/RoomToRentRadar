using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.Validators;

namespace RoomToRentRadar.Application.UseCases.Moderation;

public sealed class GetPendingRoomListingsUseCase : IGetPendingRoomListingsUseCase
{
    private readonly IRoomModerationRepository _moderationRepository;
    private readonly IUserReader? _userReader;
    private readonly IUserProfileRepository? _userProfileRepository;

    public GetPendingRoomListingsUseCase(
        IRoomModerationRepository moderationRepository,
        IUserReader? userReader = null,
        IUserProfileRepository? userProfileRepository = null)
    {
        _moderationRepository = moderationRepository ?? throw new ArgumentNullException(nameof(moderationRepository));
        _userReader = userReader;
        _userProfileRepository = userProfileRepository;
    }

    public async Task<PagedResult<PendingRoomModerationDto>> ExecuteAsync(
        GetPendingRoomModerationQuery query,
        CancellationToken cancellationToken = default)
    {
        var validated = RoomModerationValidator.ValidatePendingQuery(query);

        var (rooms, totalCount) = await _moderationRepository.GetPendingAsync(
            validated.CampusId,
            validated.Page,
            validated.PageSize,
            validated.Descending,
            cancellationToken);

        var eligibleRooms = rooms
            .Where(room => room.IsPendingModeration)
            .ToList();

        var landlordSnapshots = await LoadLandlordSnapshotsAsync(
            eligibleRooms
                .Where(room => room.LandlordId.HasValue && room.LandlordId.Value != Guid.Empty)
                .Select(room => room.LandlordId!.Value)
                .Distinct(),
            cancellationToken);

        var dtos = eligibleRooms
            .Select(room =>
            {
                LandlordModerationSnapshot? snapshot = null;
                if (room.LandlordId.HasValue)
                {
                    landlordSnapshots.TryGetValue(room.LandlordId.Value, out snapshot);
                }

                return RoomModerationMapper.ToPendingDto(room, snapshot);
            })
            .ToList();

        return new PagedResult<PendingRoomModerationDto>(
            Items: dtos,
            Page: validated.Page,
            PageSize: validated.PageSize,
            TotalCount: totalCount);
    }

    private async Task<Dictionary<Guid, LandlordModerationSnapshot>> LoadLandlordSnapshotsAsync(
        IEnumerable<Guid> landlordIds,
        CancellationToken cancellationToken)
    {
        var snapshots = new Dictionary<Guid, LandlordModerationSnapshot>();
        if (_userReader is null && _userProfileRepository is null)
        {
            return snapshots;
        }

        foreach (var landlordId in landlordIds)
        {
            var user = _userReader is not null
                ? await _userReader.GetByIdAsync(landlordId, cancellationToken)
                : null;
            var profile = _userProfileRepository is not null
                ? await _userProfileRepository.GetByUserIdAsync(landlordId, cancellationToken)
                : null;

            snapshots[landlordId] = new LandlordModerationSnapshot(
                FullName: profile?.FullName,
                Email: user?.Email.Value,
                PhoneNumber: profile?.PhoneNumber?.Value);
        }

        return snapshots;
    }
}
