namespace RoomToRentRadar.Infrastructure.Api;

public interface IDeleteApiClient
{
    Task DeleteAsync(string endpoint, CancellationToken cancellationToken = default);
}
