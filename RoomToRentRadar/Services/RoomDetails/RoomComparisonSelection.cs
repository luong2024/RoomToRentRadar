using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Models.RoomDetails;

namespace RoomToRentRadar.Services.RoomDetails;

public enum AddRoomToComparisonResult
{
    Added,
    AlreadySelected,
    LimitReached,
    InvalidRoom
}

public sealed class RoomComparisonSelection(IAuthenticationSessionService session)
{
    public const int MaximumRooms = 3;

    private readonly object _gate = new();
    private readonly List<RoomComparisonItem> _rooms = [];
    private (long Epoch, Guid? UserId) _owner;

    public IReadOnlyList<RoomComparisonItem> GetRooms()
    {
        lock (_gate)
        {
            SynchronizeSession();
            return _rooms.ToArray();
        }
    }

    public AddRoomToComparisonResult Add(RoomDetailModel room)
    {
        if (string.IsNullOrWhiteSpace(room.Id))
        {
            return AddRoomToComparisonResult.InvalidRoom;
        }

        var id = room.Id.Trim();
        lock (_gate)
        {
            SynchronizeSession();
            var index = _rooms.FindIndex(item => item.Id == id);
            if (index >= 0)
            {
                _rooms[index] = CreateSnapshot(room, id);
                return AddRoomToComparisonResult.AlreadySelected;
            }

            if (_rooms.Count == MaximumRooms)
            {
                return AddRoomToComparisonResult.LimitReached;
            }

            _rooms.Add(CreateSnapshot(room, id));
            return AddRoomToComparisonResult.Added;
        }
    }

    public RoomComparisonItem? Update(RoomComparisonItem expected, RoomDetailModel? latest)
    {
        lock (_gate)
        {
            SynchronizeSession();
            var index = _rooms.FindIndex(item => ReferenceEquals(item, expected));
            if (index < 0)
            {
                return null;
            }

            var updated = latest is not null
                ? CreateSnapshot(latest, expected.Id)
                : new RoomComparisonItem(expected.Id, expected.Title, null, null, null, null, null, [], ListingStatus.Unavailable);
            if (updated != expected)
            {
                _rooms[index] = updated;
            }

            return _rooms[index];
        }
    }

    private static RoomComparisonItem CreateSnapshot(RoomDetailModel room, string id)
    {
        var amenities = room.Amenities
            .Select(amenity => amenity.Name)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return new RoomComparisonItem(id, room.Title, room.Price, room.Deposit,
            room.AreaSquareMeters, room.Latitude, room.Longitude, Array.AsReadOnly(amenities), room.Status);
    }

    public void Remove(string id)
    {
        lock (_gate)
        {
            SynchronizeSession();
            _rooms.RemoveAll(room => room.Id == id);
        }
    }

    private void SynchronizeSession()
    {
        var current = (session.SessionEpoch, session.IsAuthenticated ? session.CurrentUser?.Id : null);
        if (_owner != current)
        {
            _rooms.Clear();
            _owner = current;
        }
    }
}
