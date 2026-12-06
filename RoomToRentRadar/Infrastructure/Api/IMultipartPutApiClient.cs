namespace RoomToRentRadar.Infrastructure.Api;

/// <summary>
/// Segregated HTTP client port for multipart PUT requests.
/// </summary>
public interface IMultipartPutApiClient
{
    Task<TResponse?> PutMultipartAsync<TResponse>(
        string endpoint,
        MultipartFormDataContent content,
        CancellationToken cancellationToken = default);
}
