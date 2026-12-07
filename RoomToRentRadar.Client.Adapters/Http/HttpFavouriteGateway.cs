using System.Globalization;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Utilities;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Favourites;

namespace RoomToRentRadar.Client.Adapters.Http;

/// <summary>
/// HTTP gateway for student favourites (<c>GET/PUT/DELETE /api/me/favourites</c>, US06, BR-FAV-01..04).
/// Auth tokens and network error normalization are handled by the shared HTTP message pipeline.
/// </summary>
public sealed class HttpFavouriteGateway : IFavouriteGateway
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<HttpFavouriteGateway>? _logger;

    public HttpFavouriteGateway(HttpClient httpClient, ILogger<HttpFavouriteGateway>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        _httpClient = httpClient;
        _logger = logger;
    }

    public async Task<PagedResult<FavouriteDto>> ListMyFavouritesAsync(
        string? campusId = null,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken ct = default)
    {
        var url = BuildListUrl(campusId, pageNumber, pageSize);
        using var response = await _httpClient.GetAsync(url, ct);
        var page = await ApiResponseReader.ReadAsync<PagedResult<FavouriteDto>>(response, _logger, ct);
        return page with { Items = RewriteCoverUrls(page.Items) };
    }

    public async Task AddFavouriteAsync(string roomId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        var url = BuildRoomUrl(roomId);
        using var response = await _httpClient.PutAsync(url, content: null, ct);
        await ApiResponseReader.EnsureSuccessAsync(response, _logger, ct);
    }

    public async Task RemoveFavouriteAsync(string roomId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        var url = BuildRoomUrl(roomId);
        using var response = await _httpClient.DeleteAsync(url, ct);
        await ApiResponseReader.EnsureSuccessAsync(response, _logger, ct);
    }

    private static string BuildListUrl(string? campusId, int pageNumber, int pageSize)
    {
        var query = new List<string>(3);
        if (!string.IsNullOrWhiteSpace(campusId))
        {
            query.Add($"campusId={Uri.EscapeDataString(campusId.Trim())}");
        }

        query.Add($"pageNumber={pageNumber.ToString(CultureInfo.InvariantCulture)}");
        query.Add($"pageSize={pageSize.ToString(CultureInfo.InvariantCulture)}");
        return $"/api/me/favourites?{string.Join("&", query)}";
    }

    private static string BuildRoomUrl(string roomId) =>
        $"/api/me/favourites/{Uri.EscapeDataString(roomId.Trim())}";

    private IReadOnlyList<FavouriteDto> RewriteCoverUrls(IReadOnlyList<FavouriteDto> items) =>
        items.Select(item => item with
        {
            Room = item.Room with
            {
                CoverThumbUrl = MediaUrlRewriter.Rewrite(item.Room.CoverThumbUrl, _httpClient.BaseAddress)
            }
        }).ToList();
}