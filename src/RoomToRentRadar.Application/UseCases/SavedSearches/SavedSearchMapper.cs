using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Application.UseCases.SavedSearches;

internal static class SavedSearchMapper
{
    public static SavedSearchCriteria ToDomainCriteria(SavedSearchCriteriaDto? dto)
    {
        if (dto is null)
        {
            throw new RequestValidationException("criteria", "Search criteria are required.");
        }

        GeoLocation? centerLocation;
        try
        {
            centerLocation = GeoLocation.FromOptional(dto.CenterLatitude, dto.CenterLongitude);
        }
        catch (InvalidLocationException ex)
        {
            throw new RequestValidationException("centerLocation", ex.Message);
        }

        GeoPolygon? polygon = null;
        if (dto.PolygonCoordinates is { Count: > 0 })
        {
            try
            {
                var locations = dto.PolygonCoordinates
                    .Select(c => new GeoLocation(c.Latitude, c.Longitude))
                    .ToList();
                polygon = new GeoPolygon(locations);
            }
            catch (DomainException ex) when (ex is InvalidLocationException or InvalidPolygonException)
            {
                throw new RequestValidationException("polygonCoordinates", ex.Message);
            }
        }

        try
        {
            return SavedSearchCriteria.Create(
                minPrice: dto.MinPrice,
                maxPrice: dto.MaxPrice,
                minArea: dto.MinArea,
                maxArea: dto.MaxArea,
                roomType: dto.RoomType,
                keyword: dto.Keyword,
                centerLocation: centerLocation,
                radiusInKm: dto.RadiusInKm,
                areaPolygon: polygon,
                amenities: dto.Amenities);
        }
        catch (InvalidSavedSearchException ex)
        {
            throw new RequestValidationException("criteria", ex.Message);
        }
    }

    public static SavedSearchDto ToDto(SavedSearch entity, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(entity);

        var criteria = entity.Criteria;
        var polygonCoords = criteria.AreaPolygon?.RawOutline
            .Select(p => new GeoPointDto(p.Latitude, p.Longitude))
            .ToList();

        var criteriaDto = new SavedSearchCriteriaDto(
            MinPrice: criteria.MinPrice,
            MaxPrice: criteria.MaxPrice,
            MinArea: criteria.MinArea,
            MaxArea: criteria.MaxArea,
            RoomType: criteria.RoomType,
            Keyword: criteria.Keyword,
            CenterLatitude: criteria.CenterLocation?.Latitude,
            CenterLongitude: criteria.CenterLocation?.Longitude,
            RadiusInKm: criteria.RadiusInKm,
            PolygonCoordinates: polygonCoords,
            Amenities: criteria.Amenities);

        var alertRule = entity.AlertRule;
        var alertRuleDto = new AlertRuleDto(
            Status: alertRule.Status,
            DailyLimit: alertRule.DailyLimit,
            AlertsSentToday: alertRule.GetAlertsSentToday(nowUtc),
            RemainingAlertsToday: alertRule.GetRemainingAlertsToday(nowUtc),
            LastAlertSentAtUtc: alertRule.LastAlertSentAtUtc,
            PausedAtUtc: alertRule.PausedAtUtc);

        return new SavedSearchDto(
            Id: entity.Id,
            UserId: entity.UserId,
            Name: entity.Name,
            Criteria: criteriaDto,
            AlertRule: alertRuleDto,
            CreatedAtUtc: entity.CreatedAtUtc,
            UpdatedAtUtc: entity.UpdatedAtUtc);
    }
}
