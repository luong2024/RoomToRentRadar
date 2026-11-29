using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Rooms;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.SavedSearches;

/// <summary>
/// Validates <see cref="SearchCriteriaDto"/> against BR-SRCH-01..07 and resolves the referenced campus.
/// </summary>
internal static class SavedSearchCriteriaBuilder
{
    public static async Task<SavedSearchCriteria> BuildAndValidateAsync(
        SearchCriteriaDto? dto,
        ICampusRepository campusRepository,
        CancellationToken ct)
    {
        if (dto is null)
        {
            throw new DomainValidationException("Criteria is required.", ProblemCodes.ValidationFailed);
        }

        if (string.IsNullOrWhiteSpace(dto.CampusId))
        {
            throw new DomainValidationException("CampusId is required.", ProblemCodes.ValidationFailed);
        }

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

        var criteria = new SavedSearchCriteria(
            campusId: dto.CampusId,
            minRentVnd: dto.MinRentVnd,
            maxRentVnd: dto.MaxRentVnd,
            minAreaM2: dto.MinAreaM2,
            maxAreaM2: dto.MaxAreaM2,
            roomTypes: dto.RoomTypes,
            maxDistanceKm: dto.MaxDistanceKm,
            sortBy: dto.Sort,
            polygon: polygon);

        var campus = await campusRepository.GetByIdAsync(criteria.CampusId, ct).ConfigureAwait(false);
        if (campus is null)
        {
            throw new DomainValidationException(
                $"Campus '{criteria.CampusId}' does not exist.",
                ProblemCodes.CampusNotFound);
        }

        return criteria;
    }
}
