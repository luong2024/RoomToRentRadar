namespace RoomToRentRadar.Data;

public interface IMapRoomCatalog
{
    Task<IReadOnlyList<RoomPublication>> ListAsync(int pageIndex, int pageSize, CancellationToken cancellationToken);
}
