namespace RoomToRentRadar.Ports.Contracts.Responses.Admin;

/// <summary>
/// Admin view of reference campus master data (US21 AC2, BR-ADM-06, ADR-012).
/// </summary>
public sealed record AdminCampusDto(
    string Id,
    string Name,
    string ShortName,
    string? Address,
    double Latitude,
    double Longitude,
    bool IsCoordinatesVerified,
    bool IsDefault,
    int SortOrder,
    DateTime? UpdatedAtUtc,
    long Version);
