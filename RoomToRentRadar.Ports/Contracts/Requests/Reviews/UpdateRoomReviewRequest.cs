namespace RoomToRentRadar.Ports.Contracts.Requests.Reviews;

/// <summary>
/// Whitelisted client input for updating an existing room review (US16 AC1, GUARDRAILS §1.5.1).
/// </summary>
public sealed record UpdateRoomReviewRequest(
    int Rating,
    string? Comment = null);
