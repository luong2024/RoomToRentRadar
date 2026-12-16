namespace RoomToRentRadar.Ports.Contracts.Requests.Admin;

public sealed record UpdateAdminCampusCommand(
    string AdminUserId,
    string CampusId,
    string? IfMatch,
    UpdateAdminCampusRequest Request);
