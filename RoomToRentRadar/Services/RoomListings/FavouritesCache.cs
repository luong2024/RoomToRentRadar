using RoomToRentRadar.Models.RoomListings;

namespace RoomToRentRadar.Services.RoomListings;

public sealed class FavouritesCache
{
    private readonly Dictionary<string, RoomListItemModel> _rooms = new(StringComparer.Ordinal);
    private readonly HashSet<string> _mutationsInFlight = new(StringComparer.Ordinal);

    public int Count => _rooms.Count;
    public long MutationVersion { get; private set; }
    public IEnumerable<RoomListItemModel> Rooms => _rooms.Values;

    public bool IsMutationInFlight(string roomId) => _mutationsInFlight.Contains(roomId);

    public RoomListItemModel GetOrDefault(string roomId, RoomListItemModel fallback) =>
        _rooms.GetValueOrDefault(roomId, fallback);

    public void Clear()
    {
        _rooms.Clear();
        _mutationsInFlight.Clear();
    }

    public void Replace(IReadOnlyList<RoomListItemModel> rooms)
    {
        _rooms.Clear();
        foreach (var room in rooms)
        {
            room.IsFavorite = true;
            room.IsFavoriteBusy = _mutationsInFlight.Contains(room.Id);
            _rooms[room.Id] = room;
        }
    }

    public RoomListItemModel Apply(RoomListItemModel room, bool isFavorite)
    {
        MutationVersion++;
        room.IsFavorite = isFavorite;
        if (isFavorite)
        {
            _rooms.TryAdd(room.Id, room);
            return _rooms[room.Id];
        }

        if (_rooms.Remove(room.Id, out var cachedRoom))
        {
            cachedRoom.IsFavorite = false;
            cachedRoom.IsFavoriteBusy = false;
        }

        return room;
    }

    public void SetBusy(RoomListItemModel room, bool isBusy)
    {
        if (isBusy)
        {
            _mutationsInFlight.Add(room.Id);
        }
        else
        {
            _mutationsInFlight.Remove(room.Id);
        }

        room.IsFavoriteBusy = isBusy;
        if (_rooms.TryGetValue(room.Id, out var cachedRoom))
        {
            cachedRoom.IsFavoriteBusy = isBusy;
        }
    }

    public void ApplyCachedState(RoomListItemModel room)
    {
        room.IsFavorite = _rooms.ContainsKey(room.Id);
        room.IsFavoriteBusy = _mutationsInFlight.Contains(room.Id);
    }
}
