using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Ports.Contracts.Requests.Rooms;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Ports.Contracts.Responses.SavedSearches;

namespace RoomToRentRadar.Application.Mappers;

internal static class SavedSearchMapper
{
    public static SavedSearchDto ToDto(SavedSearch entity)
    {
        ArgumentNullException.ThrowIfNull(entity);

        var criteria = entity.Criteria;
        var polygon = criteria.Polygon?.Vertices
            .Select(v => new GeoPointDto(v.Latitude, v.Longitude))
            .ToArray();

        var criteriaDto = new SearchCriteriaDto(
            CampusId: criteria.CampusId,
            MinRentVnd: criteria.MinRentVnd,
            MaxRentVnd: criteria.MaxRentVnd,
            MinAreaM2: criteria.MinAreaM2,
            MaxAreaM2: criteria.MaxAreaM2,
            RoomTypes: criteria.RoomTypes.Count == 0 ? null : criteria.RoomTypes,
            MaxDistanceKm: criteria.MaxDistanceKm,
            Sort: criteria.SortBy,
            Polygon: polygon);

        return new SavedSearchDto(
            Id: entity.Id,
            Name: entity.Name,
            Criteria: criteriaDto,
            AlertState: entity.AlertState,
            CreatedAtUtc: entity.CreatedAtUtc,
            UpdatedAtUtc: entity.UpdatedAtUtc);
    }
}
