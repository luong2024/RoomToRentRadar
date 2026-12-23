using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace RoomToRentRadar.Infrastructure.Api;

public class ApiClient : IApiClient, IDeleteApiClient, IPatchApiClient, IMultipartPutApiClient
{
    public static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan DefaultMultipartTimeout = TimeSpan.FromSeconds(120);

    private readonly HttpClient _httpClient;
    private readonly TimeSpan _requestTimeout;
    private readonly TimeSpan _multipartTimeout;

    public ApiClient(HttpClient httpClient)
        : this(httpClient, DefaultRequestTimeout, DefaultMultipartTimeout)
    {
    }

    internal ApiClient(HttpClient httpClient, TimeSpan requestTimeout, TimeSpan multipartTimeout)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _requestTimeout = ValidateTimeout(requestTimeout, nameof(requestTimeout));
        _multipartTimeout = ValidateTimeout(multipartTimeout, nameof(multipartTimeout));
    }

    public async Task<TResponse?> GetAsync<TResponse>(string endpoint, CancellationToken cancellationToken = default)
    {
        using var timeoutCts = CreateTimeoutTokenSource(_requestTimeout, cancellationToken);
        return await _httpClient.GetFromJsonAsync<TResponse>(endpoint, timeoutCts.Token);
    }

    public async Task<TResponse?> PutAsync<TRequest, TResponse>(string endpoint, TRequest request, CancellationToken cancellationToken = default)
    {
        using var timeoutCts = CreateTimeoutTokenSource(_requestTimeout, cancellationToken);
        using var response = await _httpClient.PutAsJsonAsync(endpoint, request, timeoutCts.Token);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<TResponse>(timeoutCts.Token);
    }

    public async Task<TResponse?> PatchAsync<TRequest, TResponse>(string endpoint, TRequest request, CancellationToken cancellationToken = default)
    {
        using var timeoutCts = CreateTimeoutTokenSource(_requestTimeout, cancellationToken);
        using var message = new HttpRequestMessage(HttpMethod.Patch, endpoint)
        {
            Content = JsonContent.Create(request)
        };
        using var response = await _httpClient.SendAsync(message, timeoutCts.Token);
        if (response.StatusCode == HttpStatusCode.BadRequest &&
            await ReadValidationFieldsAsync(response.Content, timeoutCts.Token) is { Length: > 0 } fields)
        {
            throw new ApiValidationException(fields);
        }

        response.EnsureSuccessStatusCode();
        if (response.StatusCode == HttpStatusCode.NoContent || response.Content.Headers.ContentLength == 0)
        {
            return default;
        }

        return await response.Content.ReadFromJsonAsync<TResponse>(timeoutCts.Token);
    }

    public async Task<TResponse?> PostAsync<TRequest, TResponse>(string endpoint, TRequest request, CancellationToken cancellationToken = default)
    {
        using var timeoutCts = CreateTimeoutTokenSource(_requestTimeout, cancellationToken);
        using var response = await SendPostJsonAsync(endpoint, request, parseValidationErrors: false, timeoutCts.Token);
        if (response.StatusCode == HttpStatusCode.NoContent || response.Content.Headers.ContentLength == 0)
        {
            return default;
        }

        return await response.Content.ReadFromJsonAsync<TResponse>(timeoutCts.Token);
    }

    public async Task<TResponse?> PostJsonWithValidationAsync<TRequest, TResponse>(string endpoint, TRequest request, CancellationToken cancellationToken = default)
    {
        using var timeoutCts = CreateTimeoutTokenSource(_requestTimeout, cancellationToken);
        using var response = await SendPostJsonAsync(endpoint, request, parseValidationErrors: true, timeoutCts.Token);
        if (response.StatusCode == HttpStatusCode.NoContent || response.Content.Headers.ContentLength == 0)
        {
            return default;
        }

        return await response.Content.ReadFromJsonAsync<TResponse>(timeoutCts.Token);
    }

    public async Task PostAsync<TRequest>(string endpoint, TRequest request, CancellationToken cancellationToken = default)
    {
        using var timeoutCts = CreateTimeoutTokenSource(_requestTimeout, cancellationToken);
        using var _ = await SendPostJsonAsync(endpoint, request, parseValidationErrors: false, timeoutCts.Token);
    }

    private async Task<HttpResponseMessage> SendPostJsonAsync<TRequest>(
        string endpoint,
        TRequest request,
        bool parseValidationErrors,
        CancellationToken cancellationToken)
    {
        var response = await _httpClient.PostAsJsonAsync(endpoint, request, cancellationToken);
        try
        {
            if (parseValidationErrors &&
                response.StatusCode == HttpStatusCode.BadRequest &&
                await ReadValidationFieldsAsync(response.Content, cancellationToken) is { Length: > 0 } fields)
            {
                throw new ApiValidationException(fields);
            }

            response.EnsureSuccessStatusCode();
            return response;
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    public Task<TResponse?> PostMultipartAsync<TResponse>(string endpoint, MultipartFormDataContent content, CancellationToken cancellationToken = default) =>
        SendMultipartAsync<TResponse>(HttpMethod.Post, endpoint, content, cancellationToken);

    public Task<TResponse?> PostMultipartAsync<TResponse>(string endpoint, MultipartFormDataContent content, string? idempotencyKey, CancellationToken cancellationToken = default) =>
        SendMultipartAsync<TResponse>(HttpMethod.Post, endpoint, content, cancellationToken, idempotencyKey);

    public Task<TResponse?> PutMultipartAsync<TResponse>(string endpoint, MultipartFormDataContent content, CancellationToken cancellationToken = default) =>
        SendMultipartAsync<TResponse>(HttpMethod.Put, endpoint, content, cancellationToken);

    private async Task<TResponse?> SendMultipartAsync<TResponse>(
        HttpMethod method,
        string endpoint,
        MultipartFormDataContent content,
        CancellationToken cancellationToken,
        string? idempotencyKey = null)
    {
        using var timeoutCts = CreateTimeoutTokenSource(_multipartTimeout, cancellationToken);
        using var request = new HttpRequestMessage(method, endpoint) { Content = content };
        if (!string.IsNullOrWhiteSpace(idempotencyKey))
        {
            request.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey.Trim());
        }

        using var response = await _httpClient.SendAsync(request, timeoutCts.Token);
        if (response.StatusCode == HttpStatusCode.BadRequest &&
            await ReadValidationFieldsAsync(response.Content, timeoutCts.Token) is { Length: > 0 } fields)
        {
            throw new ApiValidationException(fields);
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<TResponse>(timeoutCts.Token);
    }

    private static TimeSpan ValidateTimeout(TimeSpan timeout, string paramName)
    {
        if (timeout <= TimeSpan.Zero && timeout != Timeout.InfiniteTimeSpan)
        {
            throw new ArgumentOutOfRangeException(paramName, timeout, "Timeout must be positive or Timeout.InfiniteTimeSpan.");
        }

        return timeout;
    }

    private CancellationTokenSource CreateTimeoutTokenSource(TimeSpan desiredTimeout, CancellationToken cancellationToken)
    {
        var effectiveTimeout = _httpClient.Timeout > TimeSpan.Zero && _httpClient.Timeout < desiredTimeout
            ? _httpClient.Timeout
            : desiredTimeout;
        var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (effectiveTimeout != Timeout.InfiniteTimeSpan)
        {
            linkedCts.CancelAfter(effectiveTimeout);
        }

        return linkedCts;
    }

    private static async Task<string[]?> ReadValidationFieldsAsync(HttpContent content, CancellationToken cancellationToken)
    {
        if (content.Headers.ContentType?.MediaType is not ("application/json" or "application/problem+json"))
        {
            return null;
        }

        try
        {
            var problem = await content.ReadFromJsonAsync<JsonElement>(cancellationToken);
            if (problem.ValueKind == JsonValueKind.Object &&
                problem.TryGetProperty("errors", out var errors) &&
                errors.ValueKind == JsonValueKind.Object)
            {
                return errors.EnumerateObject().Select(field => field.Name).ToArray();
            }
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or
            NotSupportedException or IOException or HttpRequestException)
        {
            // Retain the ordinary HTTP error when the server does not return a readable validation envelope.
        }

        return null;
    }

    public async Task DeleteAsync(string endpoint, CancellationToken cancellationToken = default)
    {
        using var timeoutCts = CreateTimeoutTokenSource(_requestTimeout, cancellationToken);
        using var response = await _httpClient.DeleteAsync(endpoint, timeoutCts.Token);
        response.EnsureSuccessStatusCode();
    }
}
