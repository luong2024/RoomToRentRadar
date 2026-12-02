using System.Net;
using System.Security.Cryptography;
using System.Text;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Abstractions.Rooms;
using RoomToRentRadar.Client.Adapters.Http;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Rooms;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;

namespace RoomToRentRadar.Client.Adapters.Caching;

/// <summary>
/// Caching decorator for room search and room detail endpoints (ADR-004).
/// Implements all segregated room gateway interfaces so DI resolution from <see cref="IRoomGateway"/>
/// preserves every contract without invalid casts.
/// </summary>
public sealed class CachedRoomGateway :
    IRoomGateway,
    IRoomSearchGateway,
    IRoomDetailGateway,
    IRoomComparisonGateway,
    IRoomTravelTimesGateway,
    ICachedRoomReader
{
    private readonly IRoomGateway _inner;
    private readonly ICacheStore _cacheStore;
    private readonly IConditionalRoomDetailSource? _conditionalSource;

    public CachedRoomGateway(
        IRoomGateway inner,
        ICacheStore cacheStore,
        IConditionalRoomDetailSource? conditionalSource = null)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _cacheStore = cacheStore ?? throw new ArgumentNullException(nameof(cacheStore));
        _conditionalSource = conditionalSource ?? inner as IConditionalRoomDetailSource;
    }

    public async Task<PagedResult<RoomCardDto>> SearchRoomsAsync(
        RoomSearchRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var generation = _cacheStore.Generation;
        var result = await _inner.SearchRoomsAsync(request, ct);

        if (IsCacheableQuery(request))
        {
            await _cacheStore.SetQueryAsync(ComputeQueryKey(request), result, eTag: null, generation, ct);
        }

        return result;
    }

    public Task<AreaSearchResultDto> SearchRoomsInAreaAsync(
        AreaSearchRequest request,
        CancellationToken ct = default)
        => _inner.SearchRoomsInAreaAsync(request, ct);

    public Task<ComparisonDto> CompareRoomsAsync(
        IReadOnlyList<string> roomIds,
        string? campusId = null,
        CancellationToken ct = default)
        => _inner.CompareRoomsAsync(roomIds, campusId, ct);

    public async Task<RoomDetailDto> GetRoomDetailAsync(
        string roomId,
        string? campusId = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);

        var normalizedCampusId = NormalizeCampusId(campusId);
        var generation = _cacheStore.Generation;
        var cached = await _cacheStore.GetRoomDetailAsync(roomId, normalizedCampusId, ct);

        try
        {
            if (_conditionalSource is not null)
            {
                var conditional = await _conditionalSource.GetRoomDetailConditionalAsync(
                    roomId,
                    campusId,
                    cached?.ETag,
                    ct);

                if (conditional.NotModified && cached is not null)
                {
                    await _cacheStore.TouchRoomDetailAsync(
                        roomId,
                        normalizedCampusId,
                        conditional.ETag ?? cached.ETag,
                        generation,
                        ct);
                    return cached.Value;
                }

                var fresh = conditional.Detail ?? await _inner.GetRoomDetailAsync(roomId, campusId, ct);
                await _cacheStore.SetRoomDetailAsync(
                    roomId,
                    normalizedCampusId,
                    fresh,
                    conditional.ETag,
                    generation,
                    ct);
                return fresh;
            }

            var detail = await _inner.GetRoomDetailAsync(roomId, campusId, ct);
            await _cacheStore.SetRoomDetailAsync(roomId, normalizedCampusId, detail, eTag: null, generation, ct);
            return detail;
        }
        catch (ApiException ex) when (IsRoomGone(ex))
        {
            // BR-LST-04a: delete stale listing details when the listing no longer exists.
            await _cacheStore.RemoveRoomDetailAsync(roomId, CancellationToken.None);
            throw;
        }
    }

    public Task<IReadOnlyList<RoomCardDto>> GetSimilarRoomsAsync(
        string roomId,
        string? campusId = null,
        CancellationToken ct = default)
        => _inner.GetSimilarRoomsAsync(roomId, campusId, ct);

    public Task<TravelTimesDto> GetRoomTravelTimesAsync(
        string roomId,
        string? campusId = null,
        CancellationToken ct = default)
        => _inner.GetRoomTravelTimesAsync(roomId, campusId, ct);

    public async Task<PagedResult<RoomCardDto>?> PeekFirstPageAsync(
        RoomSearchRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!IsCacheableQuery(request))
        {
            return null;
        }

        var entry = await _cacheStore.GetQueryAsync(ComputeQueryKey(request), ct);
        return entry?.Value;
    }

    public async Task<RoomDetailDto?> PeekRoomDetailAsync(
        string roomId,
        string? campusId = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        var entry = await _cacheStore.GetRoomDetailAsync(roomId, NormalizeCampusId(campusId), ct);
        return entry?.Value;
    }

    private static bool IsCacheableQuery(RoomSearchRequest request)
        => request.PageNumber == 1 && request.PageSize > 1;

    private static string ComputeQueryKey(RoomSearchRequest request)
    {
        var url = HttpRoomGateway.BuildSearchUrl(request);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(url));
        return Convert.ToHexStringLower(hash);
    }

    private static string NormalizeCampusId(string? campusId)
        => string.IsNullOrWhiteSpace(campusId) ? string.Empty : campusId.Trim();

    private static bool IsRoomGone(ApiException ex)
        => ex.StatusCode == HttpStatusCode.NotFound
            || string.Equals(ex.ErrorCode, ProblemCodes.RoomNotFound, StringComparison.Ordinal);
}
