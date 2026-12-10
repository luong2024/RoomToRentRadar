namespace RoomToRentRadar.Application.Ports.Outbound;

public interface IRentalContractStorage
{
    Task StoreAsync(string blobKey, string mediaType, byte[] content, CancellationToken cancellationToken);
    Task<Stream> OpenAsync(string blobKey, CancellationToken cancellationToken);
    Task DeleteAsync(string blobKey, CancellationToken cancellationToken);
}
