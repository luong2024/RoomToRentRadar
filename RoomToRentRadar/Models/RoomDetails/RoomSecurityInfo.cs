namespace RoomToRentRadar.Models.RoomDetails;

public enum RoomSecurityFeature
{
    Camera,
    LockedGate,
    Guard,
    AccessControl
}

public enum RoomSecurityRatingSource
{
    TenantReviews
}

public sealed record RoomSecurityRating(
    decimal Value,
    int Scale,
    int ReviewCount,
    RoomSecurityRatingSource Source);

public sealed record RoomSecurityInfo(
    IReadOnlyList<RoomSecurityFeature> Features,
    RoomSecurityRating? Rating = null)
{
    public static RoomSecurityInfo Unspecified { get; } = new([]);
}
