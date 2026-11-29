using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Ports.Contracts.Requests.Rooms;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Services.Search.Core;

namespace RoomToRentRadar.Services.Maps.Core;

/// <summary>US05 AC2 / BR-SRCH-01: the current filters apply on top of the area.</summary>
public static class AreaSearchRequestFactory
{
    // BR-SRCH-04: "newest" is not offered inside an area, so it falls back to the default.
    private static readonly string[] AreaSorts = ["distance", "price_asc", "price_desc"];

    public static AreaSearchRequest Create(
        RoomSearchCriteria criteria,
        string campusId,
        IReadOnlyList<GeoPoint> area)
    {
        ArgumentNullException.ThrowIfNull(criteria);
        ArgumentException.ThrowIfNullOrWhiteSpace(campusId);
        ArgumentNullException.ThrowIfNull(area);

        return new AreaSearchRequest(
            campusId,
            criteria.MinRentVnd,
            criteria.MaxRentVnd,
            criteria.MinAreaM2,
            criteria.MaxAreaM2,
            criteria.RoomTypes.Count == 0 ? null : criteria.RoomTypes.ToArray(),
            criteria.MaxDistanceKm,
            AreaSorts.Contains(criteria.EffectiveSort, StringComparer.Ordinal)
                ? criteria.EffectiveSort
                : RoomSearchRequest.DefaultSort,
            area.Select(p => new GeoPointDto(p.Latitude, p.Longitude)).ToArray());
    }
}
