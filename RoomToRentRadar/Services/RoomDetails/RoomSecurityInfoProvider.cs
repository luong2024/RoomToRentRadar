using RoomToRentRadar.Models.RoomDetails;

namespace RoomToRentRadar.Services.RoomDetails;

public interface IRoomSecurityInfoProvider
{
    Task<RoomSecurityInfo> GetAsync(
        string roomId, IReadOnlyList<string> amenities, CancellationToken cancellationToken);
}

public sealed class AmenityRoomSecurityInfoProvider : IRoomSecurityInfoProvider
{
    private static readonly Dictionary<string, RoomSecurityFeature> KnownFeatures = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Camera"] = RoomSecurityFeature.Camera,
        ["CCTV"] = RoomSecurityFeature.Camera,
        ["SecurityCamera"] = RoomSecurityFeature.Camera,
        ["Security camera"] = RoomSecurityFeature.Camera,
        ["Camera an ninh"] = RoomSecurityFeature.Camera,
        ["Camera giám sát"] = RoomSecurityFeature.Camera,
        ["LockedGate"] = RoomSecurityFeature.LockedGate,
        ["Locked gate"] = RoomSecurityFeature.LockedGate,
        ["Cổng có khóa"] = RoomSecurityFeature.LockedGate,
        ["Cổng khóa"] = RoomSecurityFeature.LockedGate,
        ["SecurityGuard"] = RoomSecurityFeature.Guard,
        ["Security guard"] = RoomSecurityFeature.Guard,
        ["Bảo vệ"] = RoomSecurityFeature.Guard,
        ["AccessControl"] = RoomSecurityFeature.AccessControl,
        ["Access control"] = RoomSecurityFeature.AccessControl,
        ["Kiểm soát ra vào"] = RoomSecurityFeature.AccessControl
    };

    public Task<RoomSecurityInfo> GetAsync(
        string roomId, IReadOnlyList<string> amenities, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var features = new SortedSet<RoomSecurityFeature>();
        foreach (var amenity in amenities)
        {
            if (!string.IsNullOrWhiteSpace(amenity) && KnownFeatures.TryGetValue(amenity.Trim(), out var feature))
            {
                features.Add(feature);
            }
        }

        return Task.FromResult(features.Count == 0
            ? RoomSecurityInfo.Unspecified
            : new RoomSecurityInfo(Array.AsReadOnly(features.ToArray())));
    }
}
