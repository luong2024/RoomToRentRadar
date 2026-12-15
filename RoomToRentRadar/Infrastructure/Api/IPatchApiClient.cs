namespace RoomToRentRadar.Infrastructure.Api;

/// <summary>
/// Segregated HTTP PATCH contract for partial resource updates.
/// </summary>
public interface IPatchApiClient
{
    Task<TResponse?> PatchAsync<TRequest, TResponse>(string endpoint, TRequest request, CancellationToken cancellationToken = default);
}
