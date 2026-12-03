using RoomToRentRadar.Application.Mappers;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Ports.Inbound.UseCases.Rooms;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Rooms;

/// <summary>
/// Retrieves comparison data for 2–3 rooms side by side (US10 AC1–AC2, UC-13, BR-CPR-02, BR-LST-04a).
/// </summary>
public sealed class CompareRoomsUseCase : ICompareRoomsUseCase
{
    public const int MinRooms = 2;
    public const int MaxRooms = 3;

    private readonly IRoomRepository _roomRepository;
    private readonly IRoomPhotoRepository _photoRepository;
    private readonly IPhotoStoragePort _photoStorage;
    private readonly ICampusRepository _campusRepository;
    private readonly IUserRepository _userRepository;
    private readonly ICurrentUserContextPort _currentUserContext;

    public CompareRoomsUseCase(
        IRoomRepository roomRepository,
        IRoomPhotoRepository photoRepository,
        IPhotoStoragePort photoStorage,
        ICampusRepository campusRepository,
        IUserRepository userRepository,
        ICurrentUserContextPort currentUserContext)
    {
        _roomRepository = roomRepository ?? throw new ArgumentNullException(nameof(roomRepository));
        _photoRepository = photoRepository ?? throw new ArgumentNullException(nameof(photoRepository));
        _photoStorage = photoStorage ?? throw new ArgumentNullException(nameof(photoStorage));
        _campusRepository = campusRepository ?? throw new ArgumentNullException(nameof(campusRepository));
        _userRepository = userRepository ?? throw new ArgumentNullException(nameof(userRepository));
        _currentUserContext = currentUserContext ?? throw new ArgumentNullException(nameof(currentUserContext));
    }

    public async Task<ComparisonDto> ExecuteAsync(
        IReadOnlyList<string> roomIds,
        string? campusId = null,
        CancellationToken ct = default)
    {
        var normalizedIds = ValidateAndNormalizeIds(roomIds);

        // BR-CMP-01..03: resolve campus (explicit -> authenticated profile -> default ICTU).
        var campus = await RoomQueryHelper.ResolveCampusAsync(
            campusId, _campusRepository, _userRepository, _currentUserContext, ct).ConfigureAwait(false);

        var results = new List<CompareRoomDto>(normalizedIds.Count);
        foreach (var roomId in normalizedIds)
        {
            var room = await _roomRepository.GetByIdAsync(roomId, ct).ConfigureAwait(false);
            if (room is null)
            {
                throw new EntityNotFoundException(
                    ProblemCodes.RoomNotFound,
                    $"Room with ID '{roomId}' was not found.");
            }

            // BR-LST-04a / UC-13 A2: Available, Rented, Unpublished are visible; hidden states 404 to non-owner/non-admin.
            RoomQueryHelper.EnsureViewable(room, roomId, _currentUserContext);

            // BR-MED-05: first photo by SortOrder (tie-break by Id) is cover thumbnail; read only after visibility check.
            var photos = await _photoRepository.ListByRoomAsync(room.Id, ct).ConfigureAwait(false);
            var cover = photos
                .OrderBy(p => p.SortOrder)
                .ThenBy(p => p.Id, StringComparer.Ordinal)
                .FirstOrDefault();
            var coverThumbUrl = cover is null ? null : _photoStorage.GetPublicUrl(cover.ThumbPath);

            results.Add(RoomMapper.ToCompareRoomDto(room, campus, coverThumbUrl));
        }

        return new ComparisonDto(campus.Id, results);
    }

    private static List<string> ValidateAndNormalizeIds(IReadOnlyList<string>? roomIds)
    {
        if (roomIds is null || roomIds.Count < MinRooms || roomIds.Count > MaxRooms)
        {
            throw new DomainValidationException(
                $"Comparison requires between {MinRooms} and {MaxRooms} room IDs.",
                ProblemCodes.ValidationFailed);
        }

        var normalized = new List<string>(roomIds.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rawId in roomIds)
        {
            if (string.IsNullOrWhiteSpace(rawId))
            {
                throw new DomainValidationException(
                    "Room IDs cannot be empty or whitespace.",
                    ProblemCodes.ValidationFailed);
            }

            var trimmed = rawId.Trim();
            if (!seen.Add(trimmed))
            {
                throw new DomainValidationException(
                    $"Duplicate room ID '{trimmed}' is not allowed in comparison.",
                    ProblemCodes.ValidationFailed);
            }

            normalized.Add(trimmed);
        }

        return normalized;
    }
}
