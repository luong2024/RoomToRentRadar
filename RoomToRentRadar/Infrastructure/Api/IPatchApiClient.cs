namespace RoomToRentRadar.Infrastructure.Api;

/// <summary>
/// Segregated HTTP PATCH client contract (ISP) so existing IApiClient consumers are unaffected.
/// </summary>
public interface IPatchApiClient
{
    Task<TResponse?> PatchAsync<TRequest, TResponse>(
        string endpoint,
        TRequest request,
        CancellationToken cancellationToken = default);
}
