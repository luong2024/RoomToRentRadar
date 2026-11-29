using System.Net;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Mocks.SampleData;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Rooms;
using RoomToRentRadar.Ports.Contracts.Requests.SavedSearches;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Ports.Contracts.Responses.SavedSearches;

namespace RoomToRentRadar.Client.Adapters.Mocks;

/// <summary>
/// Deterministic in-memory <see cref="ISavedSearchGateway"/> for Debug builds (<c>UseMocks = true</c>).
/// Reuses <see cref="SavedSearch"/> and <see cref="SavedSearchCriteria"/> domain invariants for parity with the API.
/// </summary>
public sealed class MockSavedSearchGateway : ISavedSearchGateway
{
    private const string MockUserId = "mock-student";
    private readonly object _gate = new();
    private readonly List<SavedSearch> _items = [];

    public Task<IReadOnlyList<SavedSearchDto>> ListMySavedSearchesAsync(CancellationToken ct = default)
    {
        lock (_gate)
        {
            var result = _items
                .OrderByDescending(s => s.UpdatedAtUtc)
                .ThenBy(s => s.Id, StringComparer.Ordinal)
                .Select(ToDto)
                .ToArray();
            return Task.FromResult<IReadOnlyList<SavedSearchDto>>(result);
        }
    }

    public Task<SavedSearchDto> CreateSavedSearchAsync(CreateSavedSearchRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        lock (_gate)
        {
            if (_items.Count >= SavedSearch.MaxPerUser)
            {
                throw new ApiException(
                    $"Maximum {SavedSearch.MaxPerUser} saved searches allowed per user.",
                    HttpStatusCode.Conflict,
                    ProblemCodes.LimitExceeded);
            }

            var criteria = BuildCriteria(request.Criteria);
            SavedSearch entity;
            try
            {
                entity = SavedSearch.Create(
                    id: Guid.NewGuid().ToString("D"),
                    userId: MockUserId,
                    name: request.Name,
                    criteria: criteria,
                    alertState: request.AlertState,
                    utcNow: DateTime.UtcNow);
            }
            catch (DomainValidationException ex)
            {
                throw new ApiException(ex.Message, HttpStatusCode.BadRequest, ex.ErrorCode ?? ProblemCodes.ValidationFailed);
            }

            if (_items.Any(s => string.Equals(s.Name, entity.Name, StringComparison.Ordinal)))
            {
                throw new ApiException(
                    $"Saved search '{entity.Name}' already exists.",
                    HttpStatusCode.Conflict,
                    ProblemCodes.ConcurrencyConflict);
            }

            _items.Add(entity);
            return Task.FromResult(ToDto(entity));
        }
    }

    public Task<SavedSearchDto> UpdateSavedSearchAsync(
        string savedSearchId,
        UpdateSavedSearchRequest request,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(savedSearchId);
        ArgumentNullException.ThrowIfNull(request);

        lock (_gate)
        {
            var existing = FindOrThrowNotFound(savedSearchId);
            var criteria = BuildCriteria(request.Criteria);

            try
            {
                var candidate = SavedSearch.Rehydrate(
                    existing.Id,
                    existing.UserId,
                    existing.Name,
                    existing.Criteria,
                    existing.AlertState,
                    existing.CreatedAtUtc,
                    existing.UpdatedAtUtc,
                    existing.Version);
                candidate.Update(request.Name, criteria, DateTime.UtcNow);

                if (_items.Any(s => !string.Equals(s.Id, existing.Id, StringComparison.Ordinal)
                                    && string.Equals(s.Name, candidate.Name, StringComparison.Ordinal)))
                {
                    throw new ApiException(
                        $"Saved search '{candidate.Name}' already exists.",
                        HttpStatusCode.Conflict,
                        ProblemCodes.ConcurrencyConflict);
                }

                existing.Update(request.Name, criteria, candidate.UpdatedAtUtc);
            }
            catch (DomainValidationException ex)
            {
                throw new ApiException(ex.Message, HttpStatusCode.BadRequest, ex.ErrorCode ?? ProblemCodes.ValidationFailed);
            }

            return Task.FromResult(ToDto(existing));
        }
    }

    public Task DeleteSavedSearchAsync(string savedSearchId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(savedSearchId);

        lock (_gate)
        {
            var existing = FindOrThrowNotFound(savedSearchId);
            _items.Remove(existing);
            return Task.CompletedTask;
        }
    }

    public Task<SavedSearchDto> SetSavedSearchAlertAsync(
        string savedSearchId,
        SetAlertStateRequest request,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(savedSearchId);
        ArgumentNullException.ThrowIfNull(request);

        lock (_gate)
        {
            var existing = FindOrThrowNotFound(savedSearchId);
            try
            {
                existing.SetAlertState(request.AlertState, DateTime.UtcNow);
            }
            catch (DomainValidationException ex)
            {
                throw new ApiException(ex.Message, HttpStatusCode.BadRequest, ex.ErrorCode ?? ProblemCodes.ValidationFailed);
            }

            return Task.FromResult(ToDto(existing));
        }
    }

    private SavedSearch FindOrThrowNotFound(string savedSearchId) =>
        _items.FirstOrDefault(s => string.Equals(s.Id, savedSearchId, StringComparison.Ordinal))
        ?? throw new ApiException("Saved search was not found.", HttpStatusCode.NotFound, ProblemCodes.NotFound);

    private static SavedSearchCriteria BuildCriteria(SearchCriteriaDto? dto)
    {
        if (dto is null || string.IsNullOrWhiteSpace(dto.CampusId))
        {
            throw new ApiException("CampusId is required.", HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);
        }

        var campusId = dto.CampusId.Trim();
        if (!SampleCampuses.All.Any(c => string.Equals(c.Id, campusId, StringComparison.Ordinal)))
        {
            throw new ApiException($"Campus '{campusId}' does not exist.", HttpStatusCode.BadRequest, ProblemCodes.CampusNotFound);
        }

        try
        {
            GeoPolygon? polygon = null;
            if (dto.Polygon is not null)
            {
                if (dto.Polygon.Count is < GeoPolygon.MinVertices or > GeoPolygon.MaxVertices)
                {
                    throw new DomainValidationException(
                        $"A search area needs between {GeoPolygon.MinVertices} and {GeoPolygon.MaxVertices} points.",
                        ProblemCodes.ValidationFailed);
                }

                var points = dto.Polygon
                    .Select(p => p is null
                        ? throw new DomainValidationException("Polygon point cannot be null.", ProblemCodes.ValidationFailed)
                        : new GeoPoint(p.Latitude, p.Longitude))
                    .ToArray();
                polygon = new GeoPolygon(points);
            }

            return new SavedSearchCriteria(
                campusId,
                dto.MinRentVnd,
                dto.MaxRentVnd,
                dto.MinAreaM2,
                dto.MaxAreaM2,
                dto.RoomTypes,
                dto.MaxDistanceKm,
                dto.Sort,
                polygon);
        }
        catch (DomainValidationException ex)
        {
            throw new ApiException(ex.Message, HttpStatusCode.BadRequest, ex.ErrorCode ?? ProblemCodes.ValidationFailed);
        }
    }

    private static SavedSearchDto ToDto(SavedSearch entity)
    {
        var c = entity.Criteria;
        var polygon = c.Polygon?.Vertices.Select(v => new GeoPointDto(v.Latitude, v.Longitude)).ToArray();
        return new SavedSearchDto(
            entity.Id,
            entity.Name,
            new SearchCriteriaDto(
                c.CampusId,
                c.MinRentVnd,
                c.MaxRentVnd,
                c.MinAreaM2,
                c.MaxAreaM2,
                c.RoomTypes.Count == 0 ? null : c.RoomTypes,
                c.MaxDistanceKm,
                c.SortBy,
                polygon),
            entity.AlertState,
            entity.CreatedAtUtc,
            entity.UpdatedAtUtc);
    }
}
