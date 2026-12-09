using RoomToRentRadar.Models;
using RoomToRentRadar.Services;

namespace RoomToRentRadar.Data;

public interface IMapRoomPublisher
{
    Task<int> PublishAsync(RoomListing room, RoomPublicationDetails details, IReadOnlyList<ListingPhoto> photos, Guid requestId,
        string? expectedVersion, PhotoStorageOptions storage, CancellationToken cancellationToken);

    Task<bool> UpdatePublicStatusAsync(int roomId, int callerId, bool admin, string status, string version,
        string note, CancellationToken cancellationToken);

    Task<IReadOnlyList<RoomPublication>> ListPublicationsAsync(int? ownerId, string? status, int pageIndex,
        CancellationToken cancellationToken);

    Task<RoomPublication?> ReadPublicationAsync(int roomId, CancellationToken cancellationToken);
}

public sealed record RoomPublicationDetails(string Electricity = "", string Water = "", string ModerationNote = "");
public sealed record RoomPublication(RoomListing Listing, RoomPublicationDetails Details);
