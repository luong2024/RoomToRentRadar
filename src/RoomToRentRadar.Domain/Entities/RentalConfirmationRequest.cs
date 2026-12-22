namespace RoomToRentRadar.Domain.Entities;

public sealed record RentalConfirmationRoom(string RoomId, string Title, string? DisplayAddress);

public sealed record RentalContractReference(string BlobKey, string MediaType, int SizeBytes);

public sealed record RentalConfirmationRequest(
    Guid RequestId,
    Guid UserId,
    RentalConfirmationRoom Room,
    DateOnly MoveInDate,
    DateTimeOffset CreatedAt,
    DateTimeOffset SubmittedAt,
    string Status,
    int SubmissionVersion,
    RentalContractReference Contract)
{
    public const string PendingConfirmation = "pendingConfirmation";
    public const string AwaitingAssignment = "awaitingAssignment";
    public const string NeedsMoreInformation = "needsMoreInformation";
    public const string Confirmed = "confirmed";
    public const string Rejected = "rejected";

    public Guid? ReviewerId { get; init; }
    public string? UnitLabel { get; init; }
    public DateTimeOffset? DecisionAt { get; init; }
    public string? DecisionReason { get; init; }

    public RentalConfirmationRequest AssignReviewer(Guid? reviewerId, string? unitLabel) =>
        this with
        {
            ReviewerId = reviewerId,
            UnitLabel = unitLabel,
            Status = reviewerId is null ? AwaitingAssignment : PendingConfirmation
        };

    public RentalConfirmationRequest Decide(string status, string? reason, DateTimeOffset now) =>
        this with { Status = status, DecisionReason = reason, DecisionAt = now };

    public RentalConfirmationRequest Resubmit(
        RentalConfirmationRoom room, DateOnly moveInDate, RentalContractReference contract, DateTimeOffset now) =>
        this with
        {
            Room = room,
            MoveInDate = moveInDate,
            SubmittedAt = now,
            Status = PendingConfirmation,
            ReviewerId = null,
            UnitLabel = null,
            DecisionAt = null,
            DecisionReason = null,
            SubmissionVersion = checked(SubmissionVersion + 1),
            Contract = contract
        };
}
