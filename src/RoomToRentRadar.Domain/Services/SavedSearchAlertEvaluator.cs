namespace RoomToRentRadar.Domain.Services;

using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;

public sealed record AlertEvaluationResult(
    AlertEvaluationOutcome Outcome,
    bool IsEligible,
    string? Detail = null)
{
    public static AlertEvaluationResult Eligible() =>
        new(AlertEvaluationOutcome.Eligible, true);

    public static AlertEvaluationResult Rejected(AlertEvaluationOutcome outcome, string detail) =>
        new(outcome, false, detail);
}

/// <summary>
/// Pure domain service evaluating whether a room listing should trigger an alert
/// for a given saved search according to US07 business rules (AC1-AC4).
/// </summary>
public sealed class SavedSearchAlertEvaluator
{
    private const double BoundaryEpsilon = 1e-9;

    public AlertEvaluationResult Evaluate(
        SavedSearch savedSearch,
        Room room,
        DateTimeOffset nowUtc,
        bool alreadyNotified = false)
    {
        ArgumentNullException.ThrowIfNull(savedSearch);
        ArgumentNullException.ThrowIfNull(room);

        if (!room.IsDisplayable)
        {
            return AlertEvaluationResult.Rejected(
                AlertEvaluationOutcome.ListingNotDisplayable,
                "Listing must be Available and Verified to trigger alerts.");
        }

        if (room.LandlordId.HasValue && room.LandlordId.Value == savedSearch.UserId)
        {
            return AlertEvaluationResult.Rejected(
                AlertEvaluationOutcome.SelfOwnedListing,
                "Landlords do not receive alerts for their own listings.");
        }

        if (savedSearch.IsDeleting)
        {
            return AlertEvaluationResult.Rejected(
                AlertEvaluationOutcome.AlertDisabled,
                "Saved search is being deleted.");
        }

        if (savedSearch.AlertRule.Status == SavedSearchAlertStatus.Disabled)
        {
            return AlertEvaluationResult.Rejected(
                AlertEvaluationOutcome.AlertDisabled,
                "Alerts are disabled for this saved search.");
        }

        if (savedSearch.AlertRule.Status == SavedSearchAlertStatus.Paused)
        {
            return AlertEvaluationResult.Rejected(
                AlertEvaluationOutcome.AlertPaused,
                "Alerts are paused for this saved search.");
        }

        if (alreadyNotified)
        {
            return AlertEvaluationResult.Rejected(
                AlertEvaluationOutcome.AlreadyNotified,
                "An alert has already been generated for this listing and saved search.");
        }

        if (!MatchesCriteria(savedSearch.Criteria, room))
        {
            return AlertEvaluationResult.Rejected(
                AlertEvaluationOutcome.CriteriaNotMatched,
                "Listing does not match all saved search criteria.");
        }

        if (!savedSearch.AlertRule.CanSendAlert(nowUtc))
        {
            return AlertEvaluationResult.Rejected(
                AlertEvaluationOutcome.DailyLimitReached,
                $"Daily alert limit ({savedSearch.AlertRule.DailyLimit}) has been reached.");
        }

        return AlertEvaluationResult.Eligible();
    }

    public bool MatchesCriteria(SavedSearchCriteria criteria, Room room)
    {
        ArgumentNullException.ThrowIfNull(criteria);
        ArgumentNullException.ThrowIfNull(room);

        if (criteria.MinPrice.HasValue && room.Price < criteria.MinPrice.Value)
        {
            return false;
        }

        if (criteria.MaxPrice.HasValue && room.Price > criteria.MaxPrice.Value)
        {
            return false;
        }

        if (criteria.MinArea.HasValue && room.Area < criteria.MinArea.Value)
        {
            return false;
        }

        if (criteria.MaxArea.HasValue && room.Area > criteria.MaxArea.Value)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(criteria.RoomType) &&
            !string.Equals(room.RoomType?.Trim(), criteria.RoomType, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(criteria.Keyword))
        {
            var keyword = criteria.Keyword;
            var matchesText =
                (room.Title?.Contains(keyword, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (room.Address?.Contains(keyword, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (room.Description?.Contains(keyword, StringComparison.OrdinalIgnoreCase) ?? false);

            if (!matchesText)
            {
                return false;
            }
        }

        if (criteria.Amenities.Count > 0)
        {
            if (room.Amenities is null || room.Amenities.Count == 0)
            {
                return false;
            }

            foreach (var requiredAmenity in criteria.Amenities)
            {
                if (!room.Amenities.Any(a =>
                    !string.IsNullOrWhiteSpace(a) &&
                    (string.Equals(a.Trim(), requiredAmenity, StringComparison.OrdinalIgnoreCase) ||
                     a.Trim().Contains(requiredAmenity, StringComparison.OrdinalIgnoreCase))))
                {
                    return false;
                }
            }
        }

        if (criteria.CenterLocation.HasValue && criteria.RadiusInKm.HasValue)
        {
            var roomLocation = room.GetLocation();
            if (!roomLocation.HasValue)
            {
                return false;
            }

            var distanceKm = criteria.CenterLocation.Value.ExactDistanceToKm(roomLocation.Value);
            if (distanceKm > criteria.RadiusInKm.Value)
            {
                return false;
            }
        }

        if (criteria.AreaPolygon is not null)
        {
            var roomLocation = room.GetLocation();
            if (!roomLocation.HasValue || !ContainsPoint(criteria.AreaPolygon, roomLocation.Value))
            {
                return false;
            }
        }

        return true;
    }

    private static bool ContainsPoint(GeoPolygon polygon, GeoLocation point)
    {
        var rings = polygon.SearchRings;
        if (rings.Count == 0)
        {
            return false;
        }

        if (polygon.HasHole && rings.Count >= 2)
        {
            var inOuter = IsPointInOrOnRing(rings[0], point);
            var inHole = IsPointStrictlyInsideRing(rings[1], point);
            return inOuter && !inHole;
        }

        foreach (var ring in rings)
        {
            if (IsPointInOrOnRing(ring, point))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsPointInOrOnRing(IReadOnlyList<GeoLocation> ring, GeoLocation point)
    {
        if (ring.Count < 3)
        {
            return false;
        }

        for (var i = 0; i < ring.Count - 1; i++)
        {
            if (IsPointOnSegment(ring[i], ring[i + 1], point))
            {
                return true;
            }
        }

        return IsPointStrictlyInsideRing(ring, point);
    }

    private static bool IsPointStrictlyInsideRing(IReadOnlyList<GeoLocation> ring, GeoLocation point)
    {
        var inside = false;
        var count = ring.Count;
        if (count < 3)
        {
            return false;
        }

        for (int i = 0, j = count - 1; i < count; j = i++)
        {
            var xi = ring[i].Longitude;
            var yi = ring[i].Latitude;
            var xj = ring[j].Longitude;
            var yj = ring[j].Latitude;

            var intersects = ((yi > point.Latitude) != (yj > point.Latitude)) &&
                             (point.Longitude < (xj - xi) * (point.Latitude - yi) / (yj - yi) + xi);
            if (intersects)
            {
                inside = !inside;
            }
        }

        return inside;
    }

    private static bool IsPointOnSegment(GeoLocation a, GeoLocation b, GeoLocation p)
    {
        var cross = (p.Latitude - a.Latitude) * (b.Longitude - a.Longitude) -
                    (p.Longitude - a.Longitude) * (b.Latitude - a.Latitude);
        if (Math.Abs(cross) > BoundaryEpsilon)
        {
            return false;
        }

        var minLon = Math.Min(a.Longitude, b.Longitude) - BoundaryEpsilon;
        var maxLon = Math.Max(a.Longitude, b.Longitude) + BoundaryEpsilon;
        var minLat = Math.Min(a.Latitude, b.Latitude) - BoundaryEpsilon;
        var maxLat = Math.Max(a.Latitude, b.Latitude) + BoundaryEpsilon;

        return p.Longitude >= minLon && p.Longitude <= maxLon &&
               p.Latitude >= minLat && p.Latitude <= maxLat;
    }
}
