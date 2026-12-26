using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Application.UseCases.Viewings;

/// <summary>
/// Enriches viewing appointments with deduplicated room metadata and privacy-gated contact details.
/// Optional repositories keep unit tests and partial DI setups working cleanly.
/// </summary>
public sealed class ViewingAppointmentEnricher
{
    private readonly IRoomReader? _roomReader;
    private readonly IUserProfileRepository? _userProfileRepository;

    public ViewingAppointmentEnricher(
        IRoomReader? roomReader = null,
        IUserProfileRepository? userProfileRepository = null)
    {
        _roomReader = roomReader;
        _userProfileRepository = userProfileRepository;
    }

    public async Task<ViewingAppointmentDto> EnrichAsync(
        ViewingAppointment appointment,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(appointment);
        var list = await EnrichManyAsync([appointment], cancellationToken);
        return list[0];
    }

    public async Task<IReadOnlyList<ViewingAppointmentDto>> EnrichManyAsync(
        IReadOnlyList<ViewingAppointment> appointments,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(appointments);

        if (appointments.Count == 0)
        {
            return Array.Empty<ViewingAppointmentDto>();
        }

        var roomCache = new Dictionary<string, Room?>(StringComparer.OrdinalIgnoreCase);
        var profileCache = new Dictionary<Guid, UserProfile?>();

        if (_roomReader is not null)
        {
            var distinctRoomIds = appointments
                .Select(a => a.RoomId)
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (var roomId in distinctRoomIds)
            {
                roomCache[roomId] = await _roomReader.GetByIdAsync(roomId, cancellationToken);
            }
        }

        if (_userProfileRepository is not null)
        {
            var distinctUserIds = appointments
                .SelectMany(a =>
                {
                    roomCache.TryGetValue(a.RoomId, out var r);
                    var effectiveLandlordId = r?.LandlordId is { } ownerId && ownerId != Guid.Empty
                        ? ownerId
                        : a.LandlordId;
                    return new[] { a.TenantId, effectiveLandlordId };
                })
                .Where(id => id != Guid.Empty)
                .Distinct()
                .ToList();

            foreach (var userId in distinctUserIds)
            {
                profileCache[userId] = await _userProfileRepository.GetByUserIdAsync(userId, cancellationToken);
            }
        }

        var results = new List<ViewingAppointmentDto>(appointments.Count);
        foreach (var entity in appointments)
        {
            roomCache.TryGetValue(entity.RoomId, out var room);
            var effectiveLandlordId = room?.LandlordId is { } ownerId && ownerId != Guid.Empty
                ? ownerId
                : entity.LandlordId;
            profileCache.TryGetValue(entity.TenantId, out var tenantProfile);
            profileCache.TryGetValue(effectiveLandlordId, out var landlordProfile);

            var revealPhone = entity.Status == ViewingAppointmentStatus.Confirmed;
            var roomPhone = room?.ContactInformation?.ContactPhone ?? room?.LandlordPhone;
            var landlordPhone = revealPhone
                ? FirstNonEmpty(landlordProfile?.PhoneNumber?.Value, roomPhone)
                : null;
            var tenantPhone = revealPhone
                ? FirstNonEmpty(tenantProfile?.PhoneNumber?.Value)
                : null;

            results.Add(entity.ToDto() with
            {
                RoomAddress = room?.Address,
                RoomThumbnailUrl = room?.ThumbnailUrl ?? room?.ImageUrls.FirstOrDefault(),
                RoomPrice = room?.Price,
                TenantDisplayName = FirstNonEmpty(tenantProfile?.FullName),
                TenantAvatarUrl = FirstNonEmpty(tenantProfile?.AvatarUrl),
                TenantPhone = tenantPhone,
                LandlordDisplayName = FirstNonEmpty(landlordProfile?.FullName),
                LandlordAvatarUrl = FirstNonEmpty(landlordProfile?.AvatarUrl),
                LandlordPhone = landlordPhone
            });
        }

        return results;
    }

    private static string? FirstNonEmpty(params string?[] candidates)
    {
        foreach (var candidate in candidates)
        {
            if (!string.IsNullOrWhiteSpace(candidate))
            {
                return candidate.Trim();
            }
        }

        return null;
    }
}
