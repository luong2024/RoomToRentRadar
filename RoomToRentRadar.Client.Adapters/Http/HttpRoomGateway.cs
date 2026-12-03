using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Abstractions.Rooms;
using RoomToRentRadar.Client.Adapters.Utilities;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Rooms;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;

namespace RoomToRentRadar.Client.Adapters.Http;

public sealed class HttpRoomGateway :
    IRoomGateway,
    IRoomSearchGateway,
    IRoomDetailGateway,
    IRoomComparisonGateway,
    IRoomTravelTimesGateway,
    IConditionalRoomDetailSource
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<HttpRoomGateway>? _logger;

    public HttpRoomGateway(HttpClient httpClient, ILogger<HttpRoomGateway>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        _httpClient = httpClient;
        _logger = logger;
    }

    public async Task<PagedResult<RoomCardDto>> SearchRoomsAsync(RoomSearchRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        using var response = await _httpClient.GetAsync(BuildSearchUrl(request), ct);
        var page = await ApiResponseReader.ReadAsync<PagedResult<RoomCardDto>>(response, _logger, ct);
        return page with { Items = ReachableCovers(page.Items) };
    }

    public async Task<AreaSearchResultDto> SearchRoomsInAreaAsync(AreaSearchRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        // The area travels in the body; enums go as names, as the contract says.
        using var response = await _httpClient.PostAsJsonAsync(
            "/api/rooms/area-search", request, ApiResponseReader.JsonOptions, ct);
        var result = await ApiResponseReader.ReadAsync<AreaSearchResultDto>(response, _logger, ct);
        return result with { Items = ReachableCovers(result.Items) };
    }

    public async Task<ComparisonDto> CompareRoomsAsync(IReadOnlyList<string> roomIds, string? campusId = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(roomIds);
        using var response = await _httpClient.GetAsync(BuildCompareUrl(roomIds, campusId), ct);
        var comparison = await ApiResponseReader.ReadAsync<ComparisonDto>(response, _logger, ct);
        return comparison with
        {
            Rooms = comparison.Rooms
                .Select(room => room with { CoverThumbUrl = Reachable(room.CoverThumbUrl) })
                .ToList()
        };
    }

    public async Task<RoomDetailDto> GetRoomDetailAsync(string roomId, string? campusId = null, CancellationToken ct = default)
    {
        var result = await GetRoomDetailConditionalAsync(roomId, campusId, ifNoneMatch: null, ct);
        return result.Detail ?? throw new ApiException("Server returned an empty body.", HttpStatusCode.OK);
    }

    public async Task<ConditionalRoomDetailResult> GetRoomDetailConditionalAsync(
        string roomId,
        string? campusId = null,
        string? ifNoneMatch = null,
        CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, BuildRoomSubResourceUrl(roomId, string.Empty, campusId));
        if (!string.IsNullOrWhiteSpace(ifNoneMatch))
        {
            request.Headers.TryAddWithoutValidation("If-None-Match", ifNoneMatch);
        }

        using var response = await _httpClient.SendAsync(request, ct);
        var eTag = response.Headers.ETag?.ToString();
        // Check 304 before ApiResponseReader, which throws for any non-2xx status.
        if (response.StatusCode == HttpStatusCode.NotModified)
        {
            return new ConditionalRoomDetailResult(Detail: null, ETag: eTag, NotModified: true);
        }

        var detail = await ApiResponseReader.ReadAsync<RoomDetailDto>(response, _logger, ct);
        var rewritten = detail with
        {
            Photos = detail.Photos
                .Select(photo => photo with
                {
                    ThumbUrl = Reachable(photo.ThumbUrl)!,
                    MediumUrl = Reachable(photo.MediumUrl)!,
                    OriginalUrl = Reachable(photo.OriginalUrl)!
                })
                .ToList()
        };
        return new ConditionalRoomDetailResult(rewritten, eTag, NotModified: false);
    }

    public async Task<IReadOnlyList<RoomCardDto>> GetSimilarRoomsAsync(string roomId, string? campusId = null, CancellationToken ct = default)
    {
        using var response = await _httpClient.GetAsync(BuildRoomSubResourceUrl(roomId, "/similar", campusId), ct);
        var cards = await ApiResponseReader.ReadAsync<List<RoomCardDto>>(response, _logger, ct);
        return ReachableCovers(cards);
    }

    public async Task<TravelTimesDto> GetRoomTravelTimesAsync(string roomId, string? campusId = null, CancellationToken ct = default)
    {
        using var response = await _httpClient.GetAsync(BuildRoomSubResourceUrl(roomId, "/travel-times", campusId), ct);
        return await ApiResponseReader.ReadAsync<TravelTimesDto>(response, _logger, ct);
    }

    private static string BuildRoomSubResourceUrl(string roomId, string suffix, string? campusId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        var path = $"/api/rooms/{Uri.EscapeDataString(roomId)}{suffix}";
        return string.IsNullOrWhiteSpace(campusId)
            ? path
            : $"{path}?campusId={Uri.EscapeDataString(campusId.Trim())}";
    }

    private static string BuildCompareUrl(IReadOnlyList<string> roomIds, string? campusId)
    {
        var idsParam = string.Join(",", roomIds.Select(id => Uri.EscapeDataString((id ?? string.Empty).Trim())));
        var url = $"/api/rooms/compare?ids={idsParam}";
        return string.IsNullOrWhiteSpace(campusId)
            ? url
            : $"{url}&campusId={Uri.EscapeDataString(campusId.Trim())}";
    }

    private IReadOnlyList<RoomCardDto> ReachableCovers(IReadOnlyList<RoomCardDto> cards) =>
        cards.Select(card => card with { CoverThumbUrl = Reachable(card.CoverThumbUrl) }).ToList();

    private string? Reachable(string? mediaUrl) => MediaUrlRewriter.Rewrite(mediaUrl, _httpClient.BaseAddress);

    internal static string BuildSearchUrl(RoomSearchRequest request)
    {
        var query = new List<string>(10);
        if (request.CampusId is not null)
        {
            query.Add($"campusId={Uri.EscapeDataString(request.CampusId)}");
        }

        if (request.MinRentVnd is { } minRentVnd)
        {
            query.Add($"minRentVnd={minRentVnd.ToString(CultureInfo.InvariantCulture)}");
        }

        if (request.MaxRentVnd is { } maxRentVnd)
        {
            query.Add($"maxRentVnd={maxRentVnd.ToString(CultureInfo.InvariantCulture)}");
        }

        if (request.MinAreaM2 is { } minAreaM2)
        {
            query.Add($"minAreaM2={minAreaM2.ToString(CultureInfo.InvariantCulture)}");
        }

        if (request.MaxAreaM2 is { } maxAreaM2)
        {
            query.Add($"maxAreaM2={maxAreaM2.ToString(CultureInfo.InvariantCulture)}");
        }

        if (request.RoomTypes is not null)
        {
            query.Add($"roomTypes={Uri.EscapeDataString(string.Join(",", request.RoomTypes.Select(t => t.ToString())))}");
        }

        if (request.MaxDistanceKm is { } maxDistanceKm)
        {
            query.Add($"maxDistanceKm={maxDistanceKm.ToString(CultureInfo.InvariantCulture)}");
        }

        // Present-but-empty sort must still be sent: the server rejects it instead of applying the default.
        if (request.Sort is not null)
        {
            query.Add($"sort={Uri.EscapeDataString(request.Sort)}");
        }

        query.Add($"pageNumber={request.PageNumber.ToString(CultureInfo.InvariantCulture)}");
        query.Add($"pageSize={request.PageSize.ToString(CultureInfo.InvariantCulture)}");
        return $"/api/rooms?{string.Join("&", query)}";
    }
}