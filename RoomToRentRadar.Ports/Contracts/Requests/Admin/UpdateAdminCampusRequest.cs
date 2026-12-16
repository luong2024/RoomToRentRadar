namespace RoomToRentRadar.Ports.Contracts.Requests.Admin;

/// <summary>
/// Whitelisted request body for updating reference campus master data (US21 AC2, BR-ADM-06).
/// Server-managed fields (Id, IsDefault, SortOrder, Version, UpdatedAtUtc) are excluded (Guardrail §1.5.1).
/// </summary>
public sealed record UpdateAdminCampusRequest(
    string Name,
    string ShortName,
    string? Address,
    double Latitude,
    double Longitude,
    bool IsCoordinatesVerified);
