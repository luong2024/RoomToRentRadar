using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;

public sealed record SavedSearchGeoPointRequest(double Latitude, double Longitude);

public sealed record SavedSearchCriteriaRequest(
    decimal? MinPrice = null,
    decimal? MaxPrice = null,
    double? MinArea = null,
    double? MaxArea = null,
    string? RoomType = null,
    string? Keyword = null,
    double? CenterLatitude = null,
    double? CenterLongitude = null,
    double? RadiusInKm = null,
    IReadOnlyList<SavedSearchGeoPointRequest>? PolygonCoordinates = null,
    IReadOnlyList<string>? Amenities = null)
{
    public SavedSearchCriteriaDto ToDto() => new(
        MinPrice: MinPrice,
        MaxPrice: MaxPrice,
        MinArea: MinArea,
        MaxArea: MaxArea,
        RoomType: RoomType,
        Keyword: Keyword,
        CenterLatitude: CenterLatitude,
        CenterLongitude: CenterLongitude,
        RadiusInKm: RadiusInKm,
        PolygonCoordinates: PolygonCoordinates?
            .Select(p => new GeoPointDto(p.Latitude, p.Longitude))
            .ToList(),
        Amenities: Amenities);
}

public sealed record CreateSavedSearchRequest(
    string Name,
    SavedSearchCriteriaRequest Criteria,
    bool AlertEnabled = true,
    int DailyLimit = AlertRule.DefaultDailyLimit);

public sealed record UpdateSavedSearchRequest(
    string Name,
    SavedSearchCriteriaRequest Criteria);

public sealed record UpdateSavedSearchAlertRuleRequest(
    SavedSearchAlertStatus? Status = null,
    int? DailyLimit = null);
