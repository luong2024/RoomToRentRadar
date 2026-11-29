using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.UseCases.Favourites;

internal static class FavouriteRoomListProjection
{
    internal static async Task<IReadOnlyList<FavouriteRoomItemDto>> ProjectAsync(
        IReadOnlyList<FavouriteRoom> favourites,
        IRoomRepository roomRepository,
        CancellationToken cancellationToken)
    {
        if (favourites.Count == 0)
        {
            return [];
        }

        var orderedFavourites = favourites
            .OrderByDescending(f => f.CreatedAtUtc)
            .ThenBy(f => f.RoomId, StringComparer.Ordinal)
            .ToList();

        var roomIds = orderedFavourites
            .Select(f => f.RoomId)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var rooms = await roomRepository.GetByIdsAsync(roomIds, cancellationToken);
        var roomsById = rooms
            .GroupBy(r => r.Id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        return orderedFavourites
            .Select(favourite =>
            {
                roomsById.TryGetValue(favourite.RoomId, out var room);
                return FavouriteRoomMapper.ToDto(favourite, room);
            })
            .ToList();
    }
}
