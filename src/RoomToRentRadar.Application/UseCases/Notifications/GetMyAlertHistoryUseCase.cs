using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;

namespace RoomToRentRadar.Application.UseCases.Notifications;

public sealed class GetMyAlertHistoryUseCase : IGetMyAlertHistoryUseCase
{
    private const int DefaultMaxItems = 50;
    private const int UpperMaxItems = 100;

    private readonly ISavedSearchRepository _savedSearchRepository;
    private readonly ISavedSearchAlertLogRepository _alertLogRepository;
    private readonly IRoomReader _roomReader;

    public GetMyAlertHistoryUseCase(
        ISavedSearchRepository savedSearchRepository,
        ISavedSearchAlertLogRepository alertLogRepository,
        IRoomReader roomReader)
    {
        _savedSearchRepository = savedSearchRepository ?? throw new ArgumentNullException(nameof(savedSearchRepository));
        _alertLogRepository = alertLogRepository ?? throw new ArgumentNullException(nameof(alertLogRepository));
        _roomReader = roomReader ?? throw new ArgumentNullException(nameof(roomReader));
    }

    public async Task<AlertHistoryListResultDto> ExecuteAsync(
        Guid userId,
        int maxItems = DefaultMaxItems,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            throw new RequestValidationException("userId", "A valid authenticated user is required.");
        }

        var clampedLimit = Math.Clamp(maxItems <= 0 ? DefaultMaxItems : maxItems, 1, UpperMaxItems);
        var searches = await _savedSearchRepository.GetByUserIdAsync(userId, cancellationToken);
        if (searches.Count == 0)
        {
            return new AlertHistoryListResultDto([], 0);
        }

        var searchNames = searches.ToDictionary(s => s.Id, s => s.Name);
        var allRecords = new List<Domain.Entities.SavedSearchAlertRecord>();

        foreach (var search in searches)
        {
            var records = await _alertLogRepository.GetBySavedSearchIdAsync(search.Id, cancellationToken);
            allRecords.AddRange(records.Where(r => r.QuotaConsumed));
        }

        var ordered = allRecords
            .OrderByDescending(r => r.MatchedAtUtc)
            .Take(clampedLimit)
            .ToList();

        var roomIds = ordered.Select(r => r.RoomId).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var rooms = await _roomReader.GetByIdsAsync(roomIds, cancellationToken);
        var roomsById = rooms.ToDictionary(r => r.Id, StringComparer.OrdinalIgnoreCase);

        var items = ordered.Select(record =>
        {
            roomsById.TryGetValue(record.RoomId, out var room);
            searchNames.TryGetValue(record.SavedSearchId, out var searchName);

            return new AlertHistoryItemDto(
                AlertRecordId: record.Id,
                SavedSearchId: record.SavedSearchId,
                SavedSearchName: searchName ?? "Saved Search",
                RoomId: record.RoomId,
                RoomTitle: room?.Title,
                RoomPrice: room?.Price,
                RoomAddress: room?.Address,
                MatchedAtUtc: record.MatchedAtUtc,
                DispatchStatus: record.DispatchStatus,
                DispatchedAtUtc: record.DispatchedAtUtc);
        }).ToList();

        return new AlertHistoryListResultDto(items, items.Count);
    }
}
