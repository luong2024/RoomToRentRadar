using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Ports.Contracts.Requests.SavedSearches;
using RoomToRentRadar.Ports.Contracts.Responses.SavedSearches;

namespace RoomToRentRadar.Client.Adapters.Http;

/// <summary>HTTP client gateway for <c>/api/me/saved-searches</c> (T07.1, UC-07, UC-08).</summary>
public sealed class HttpSavedSearchGateway : ISavedSearchGateway
{
    private const string BaseRoute = "/api/me/saved-searches";

    private readonly HttpClient _httpClient;
    private readonly ILogger<HttpSavedSearchGateway>? _logger;

    public HttpSavedSearchGateway(HttpClient httpClient, ILogger<HttpSavedSearchGateway>? logger = null)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _logger = logger;
    }

    public async Task<IReadOnlyList<SavedSearchDto>> ListMySavedSearchesAsync(CancellationToken ct = default)
    {
        using var response = await _httpClient.GetAsync(BaseRoute, ct);
        var items = await ApiResponseReader.ReadAsync<List<SavedSearchDto>>(response, _logger, ct);
        return items ?? [];
    }

    public async Task<SavedSearchDto> CreateSavedSearchAsync(CreateSavedSearchRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await _httpClient.PostAsJsonAsync(BaseRoute, request, ApiResponseReader.JsonOptions, ct);
        return await ApiResponseReader.ReadAsync<SavedSearchDto>(response, _logger, ct);
    }

    public async Task<SavedSearchDto> UpdateSavedSearchAsync(
        string savedSearchId,
        UpdateSavedSearchRequest request,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(savedSearchId);
        ArgumentNullException.ThrowIfNull(request);

        var url = $"{BaseRoute}/{Uri.EscapeDataString(savedSearchId)}";
        using var response = await _httpClient.PutAsJsonAsync(url, request, ApiResponseReader.JsonOptions, ct);
        return await ApiResponseReader.ReadAsync<SavedSearchDto>(response, _logger, ct);
    }

    public async Task DeleteSavedSearchAsync(string savedSearchId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(savedSearchId);

        var url = $"{BaseRoute}/{Uri.EscapeDataString(savedSearchId)}";
        using var response = await _httpClient.DeleteAsync(url, ct);
        await ApiResponseReader.EnsureSuccessAsync(response, _logger, ct);
    }

    public async Task<SavedSearchDto> SetSavedSearchAlertAsync(
        string savedSearchId,
        SetAlertStateRequest request,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(savedSearchId);
        ArgumentNullException.ThrowIfNull(request);

        var url = $"{BaseRoute}/{Uri.EscapeDataString(savedSearchId)}/alert";
        using var response = await _httpClient.PutAsJsonAsync(url, request, ApiResponseReader.JsonOptions, ct);
        return await ApiResponseReader.ReadAsync<SavedSearchDto>(response, _logger, ct);
    }
}
