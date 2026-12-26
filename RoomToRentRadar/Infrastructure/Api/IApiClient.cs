namespace RoomToRentRadar.Infrastructure.Api;

/// <summary>
/// Shared HTTP API client contract for communicating with the RoomToRentRadar Backend API.
/// </summary>
public interface IApiClient
{
    Task<TResponse?> GetAsync<TResponse>(string endpoint, CancellationToken cancellationToken = default);
    Task<TResponse?> PutAsync<TRequest, TResponse>(string endpoint, TRequest request, CancellationToken cancellationToken = default);
    Task<TResponse?> PatchAsync<TRequest, TResponse>(string endpoint, TRequest request, CancellationToken cancellationToken = default) => Task.FromResult<TResponse?>(default);
    Task<TResponse?> PostAsync<TRequest, TResponse>(string endpoint, TRequest request, CancellationToken cancellationToken = default) => Task.FromResult<TResponse?>(default);
    Task<TResponse?> PostJsonWithValidationAsync<TRequest, TResponse>(string endpoint, TRequest request, CancellationToken cancellationToken = default) =>
        PostAsync<TRequest, TResponse>(endpoint, request, cancellationToken);
    Task PostAsync<TRequest>(string endpoint, TRequest request, CancellationToken cancellationToken = default) => PostAsync<TRequest, object>(endpoint, request, cancellationToken);
    Task<TResponse?> PostMultipartAsync<TResponse>(string endpoint, MultipartFormDataContent content, CancellationToken cancellationToken = default) => Task.FromResult<TResponse?>(default);
    Task<TResponse?> PostMultipartAsync<TResponse>(string endpoint, MultipartFormDataContent content, string? idempotencyKey, CancellationToken cancellationToken = default) =>
        PostMultipartAsync<TResponse>(endpoint, content, cancellationToken);
}
