namespace RoomToRentRadar.Ports.Contracts.Requests.Reviews;

/// <summary>
/// Whitelisted client input for creating a room review (US16 AC1, GUARDRAILS §1.5.1).
/// </summary>
public sealed record CreateRoomReviewRequest(
    int Rating,
    string? Comment = null);
