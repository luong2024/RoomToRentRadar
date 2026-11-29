using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Ports.Models.Listings;
using RoomToRentRadar.Shared.Listings;

namespace RoomToRentRadar.Api.Features.Listings;

public static class ListingQueryValidator
{
    public static bool TryCreate(
        ListingQueryParameters parameters,
        out ListingQuery query,
        out ProblemDetails? problem,
        bool allowDistanceSort = false)
    {
        query = null!;
        problem = null;

        if (!TryParseLimit(parameters.Limit, out var limit, out problem)
            || !TryParseSort(parameters.Sort, allowDistanceSort, out var sort, out problem)
            || !TryParsePriceRange(parameters.MinPrice, parameters.MaxPrice, out problem)
            || !TryParseAreaRange(parameters.MinAreaM2, parameters.MaxAreaM2, out problem)
            || !TryParseBedrooms(parameters.Bedrooms, out problem)
            || !TryParseRoomType(parameters.RoomType, out var roomType, out problem)
            || !TryCreateCampusFilter(parameters, out var campus, out problem))
        {
            return false;
        }

        var filters = new ListingFilters(
            parameters.MinPrice,
            parameters.MaxPrice,
            parameters.MinAreaM2,
            parameters.MaxAreaM2,
            parameters.Bedrooms,
            roomType,
            campus);

        query = new ListingQuery(
            limit,
            string.IsNullOrWhiteSpace(parameters.Cursor) ? null : parameters.Cursor,
            sort,
            filters);
        return true;
    }

    private static bool TryParseLimit(int? requested, out int limit, out ProblemDetails? problem)
    {
        limit = requested ?? ListingLimits.DefaultPageLimit;
        problem = null;

        if (limit is < 1 or > ListingLimits.MaximumPageLimit)
        {
            problem = ListingProblemFactory.InvalidQuery(
                ListingProblemFactory.InvalidLimit,
                $"limit must be between 1 and {ListingLimits.MaximumPageLimit}.");
            return false;
        }

        return true;
    }

    private static bool TryParseSort(
        string? requested,
        bool allowDistanceSort,
        out ListingSort sort,
        out ProblemDetails? problem)
    {
        sort = ListingSort.Newest;
        problem = null;

        if (requested is not null && !ListingSortWire.TryParse(requested, out sort))
        {
            problem = ListingProblemFactory.InvalidQuery(
                ListingProblemFactory.InvalidSort,
                SortMessage(allowDistanceSort));
            return false;
        }

        // Distance needs the drawn area (or an explicit origin), so it belongs to
        // the area search endpoint only.
        if (sort == ListingSort.DistanceAsc && !allowDistanceSort)
        {
            problem = ListingProblemFactory.InvalidQuery(
                ListingProblemFactory.InvalidSort,
                SortMessage(allowDistanceSort: false));
            return false;
        }

        return true;
    }

    private static bool TryParsePriceRange(
        long? minPrice,
        long? maxPrice,
        out ProblemDetails? problem)
    {
        problem = null;

        if (minPrice is < 0 || maxPrice is < 0)
        {
            problem = ListingProblemFactory.InvalidQuery(
                ListingProblemFactory.InvalidPriceRange,
                "min_price and max_price must be non-negative.");
            return false;
        }

        if (minPrice is { } min && maxPrice is { } max && min > max)
        {
            problem = ListingProblemFactory.InvalidQuery(
                ListingProblemFactory.InvalidPriceRange,
                "min_price cannot be greater than max_price.");
            return false;
        }

        return true;
    }

    private static bool TryParseAreaRange(
        double? minArea,
        double? maxArea,
        out ProblemDetails? problem)
    {
        problem = null;

        if (!IsValidArea(minArea) || !IsValidArea(maxArea))
        {
            problem = ListingProblemFactory.InvalidQuery(
                ListingProblemFactory.InvalidAreaRange,
                "min_area_m2 and max_area_m2 must be finite and non-negative.");
            return false;
        }

        if (minArea is { } min && maxArea is { } max && min > max)
        {
            problem = ListingProblemFactory.InvalidQuery(
                ListingProblemFactory.InvalidAreaRange,
                "min_area_m2 cannot be greater than max_area_m2.");
            return false;
        }

        return true;
    }

    private static bool TryParseBedrooms(int? requested, out ProblemDetails? problem)
    {
        problem = null;

        if (requested is < 0 or > ListingLimits.MaximumBedrooms)
        {
            problem = ListingProblemFactory.InvalidQuery(
                ListingProblemFactory.InvalidBedrooms,
                $"bedrooms must be between 0 and {ListingLimits.MaximumBedrooms}.");
            return false;
        }

        return true;
    }

    private static bool TryParseRoomType(
        string? requested,
        out RoomType? roomType,
        out ProblemDetails? problem)
    {
        roomType = null;
        problem = null;

        if (requested is null)
        {
            return true;
        }

        if (!RoomTypeWire.TryParse(requested, out var parsed))
        {
            problem = ListingProblemFactory.InvalidQuery(
                ListingProblemFactory.InvalidRoomType,
                "room_type must be one of: single_room, shared_room, studio, apartment, house.");
            return false;
        }

        roomType = parsed;
        return true;
    }

    private static string SortMessage(bool allowDistanceSort)
        => allowDistanceSort
            ? "sort must be one of: newest, price_asc, price_desc, area_desc, distance_asc."
            : "sort must be one of: newest, price_asc, price_desc, area_desc.";

    private static bool IsValidArea(double? area)
        => area is not { } value || (double.IsFinite(value) && value >= 0d);

    /// <summary>
    /// The campus triple is all-or-nothing: the coordinates alone cannot filter, and
    /// a radius alone has no centre.
    /// </summary>
    private static bool TryCreateCampusFilter(
        ListingQueryParameters parameters,
        out CampusFilter? campus,
        out ProblemDetails? problem)
    {
        campus = null;
        problem = null;

        var hasLat = parameters.CampusLat is not null;
        var hasLng = parameters.CampusLng is not null;
        var hasDistance = parameters.MaxDistanceKm is not null;

        if (!hasLat && !hasLng && !hasDistance)
        {
            return true;
        }

        if (!hasLat || !hasLng || !hasDistance)
        {
            problem = ListingProblemFactory.InvalidQuery(
                ListingProblemFactory.InvalidCampusFilter,
                "campus_lat, campus_lng and max_distance_km must be provided together.");
            return false;
        }

        var lat = parameters.CampusLat!.Value;
        var lng = parameters.CampusLng!.Value;
        if (!double.IsFinite(lat) || lat is < -90d or > 90d
            || !double.IsFinite(lng) || lng is < -180d or > 180d)
        {
            problem = ListingProblemFactory.InvalidQuery(
                ListingProblemFactory.InvalidCampusCoordinates,
                "campus_lat must be within [-90, 90] and campus_lng within [-180, 180].");
            return false;
        }

        var maxDistanceKm = parameters.MaxDistanceKm!.Value;
        if (!double.IsFinite(maxDistanceKm)
            || maxDistanceKm <= 0d
            || maxDistanceKm > ListingLimits.MaximumDistanceKm)
        {
            problem = ListingProblemFactory.InvalidQuery(
                ListingProblemFactory.InvalidDistanceRange,
                "max_distance_km must be greater than 0 and at most "
                + $"{ListingLimits.MaximumDistanceKm.ToString("0", CultureInfo.InvariantCulture)}.");
            return false;
        }

        campus = new CampusFilter(lat, lng, maxDistanceKm);
        return true;
    }
}
