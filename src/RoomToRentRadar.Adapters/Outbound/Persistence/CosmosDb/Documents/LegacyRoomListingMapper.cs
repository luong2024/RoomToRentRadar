using Microsoft.Azure.Cosmos.Spatial;
using Newtonsoft.Json.Linq;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;

internal static class LegacyRoomListingMapper
{
    public static (RoomListingDocument? Listing, string RejectionReason) Map(JObject doc, string id)
    {
        var validationReasons = new List<string>();

        var campusId = doc["campusId"]?.ToString();
        if (string.IsNullOrWhiteSpace(campusId))
        {
            validationReasons.Add("Missing mandatory campusId");
        }

        var price = (decimal?)doc["monthlyRentAmount"] ?? (decimal?)doc["price"];
        if (price is null or <= 0m)
        {
            validationReasons.Add("Missing or non-positive price/monthlyRentAmount");
        }

        var area = (double?)doc["areaSquareMeters"] ?? (double?)doc["area"];
        if (area is null or <= 0.0 || !double.IsFinite(area.Value))
        {
            validationReasons.Add("Missing or invalid areaSquareMeters/area");
        }

        var lat = (double?)doc["latitude"];
        var lon = (double?)doc["longitude"];
        if (lat is null || lon is null ||
            !double.IsFinite(lat.Value) || !double.IsFinite(lon.Value) ||
            lat.Value is < -90.0 or > 90.0 || lon.Value is < -180.0 or > 180.0)
        {
            validationReasons.Add("Missing or invalid coordinates (latitude/longitude)");
        }

        if (validationReasons.Count > 0)
        {
            return (null, string.Join("; ", validationReasons));
        }

        var isVerified = ((int?)doc["verificationStatus"] == 2) || ((bool?)doc["isVerified"] == true);
        var status = MapLegacyStatusToListingStatus((int?)doc["status"]);

        return (new RoomListingDocument
        {
            Id = id,
            CampusId = campusId!,
            Title = doc["title"]?.ToString() ?? $"Phòng trọ {id}",
            Description = doc["description"]?.ToString() ?? string.Empty,
            MonthlyRentAmount = price!.Value,
            MonthlyRentCurrency = doc["monthlyRentCurrency"]?.ToString() ?? "VND",
            AreaSquareMeters = area!.Value,
            Address = doc["address"]?.ToString() ?? string.Empty,
            Latitude = lat!.Value,
            Longitude = lon!.Value,
            Location = new Point(lon.Value, lat.Value),
            Status = status,
            VerificationStatus = isVerified ? 2 : 0, // 2 = Verified (AC4 requirement)
            ThumbnailUrl = doc["thumbnailUrl"]?.ToString(),
            CreatedAtUtc = (DateTime?)doc["createdAtUtc"] ?? (DateTime?)doc["lastUpdatedDate"] ?? DateTime.UtcNow
        }, string.Empty);
    }

    private static int MapLegacyStatusToListingStatus(int? legacyStatus) => legacyStatus switch
    {
        0 => 0, // Available -> Available
        1 => 1, // Rented -> Occupied
        2 => 2, // Pending -> Reserved
        3 => 3, // UnderMaintenance -> Hidden
        _ => 3  // Unknown legacy state must not become bookable.
    };
}
