using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Utilities;
using RoomToRentRadar.Ports.Contracts.Requests.Rooms;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;

namespace RoomToRentRadar.Client.Adapters.Http;

public sealed class HttpDirectionsGateway : IDirectionsGateway
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<HttpDirectionsGateway>? _logger;

    public HttpDirectionsGateway(HttpClient httpClient, ILogger<HttpDirectionsGateway>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        _httpClient = httpClient;
        _logger = logger;
    }

    public async Task<DirectionsDto> GetRoomDirectionsAsync(
        string roomId,
        DirectionsRequest request,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        ArgumentNullException.ThrowIfNull(request);

        using var response = await _httpClient.PostAsJsonAsync(
            $"/api/rooms/{Uri.EscapeDataString(roomId)}/directions",
            request,
            ApiResponseReader.JsonOptions,
            ct);

        return await ApiResponseReader.ReadAsync<DirectionsDto>(response, _logger, ct);
    }
}
