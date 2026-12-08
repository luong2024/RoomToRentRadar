namespace RoomToRentRadar.Ports.Contracts.Responses.Reviews;

/// <summary>
/// Public projection of a student review for a room (US16 AC1, AC2; least-privilege §1.5.6).
/// </summary>
public sealed record RoomReviewDto(
    string Id,
    string RoomId,
    string StudentId,
    string StudentName,
    int Rating,
    string? Comment,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    string ConcurrencyToken);
