namespace RoomToRentRadar.Models.RentalConfirmations;

internal enum RentalRequestStatus
{
    Unknown,
    AwaitingAssignment,
    PendingConfirmation,
    NeedsMoreInformation,
    Confirmed,
    Rejected
}

internal static class RentalRequestStatusParser
{
    public static RentalRequestStatus Parse(string? status) => status switch
    {
        "awaitingAssignment" => RentalRequestStatus.AwaitingAssignment,
        "pendingConfirmation" => RentalRequestStatus.PendingConfirmation,
        "needsMoreInformation" => RentalRequestStatus.NeedsMoreInformation,
        "confirmed" => RentalRequestStatus.Confirmed,
        "rejected" => RentalRequestStatus.Rejected,
        _ => RentalRequestStatus.Unknown
    };
}

public sealed record RentalRoom(string RoomId, string Title, string? DisplayAddress, string? UnitLabel);
public sealed record RentalContract(string MediaType, int SizeBytes);
public sealed record RentalConfirmation(
    Guid RequestId, RentalRoom Room, DateOnly MoveInDate, DateTimeOffset CreatedAt, DateTimeOffset SubmittedAt,
    string Status, int SubmissionVersion, RentalContract Contract, string? NeedsMoreInformationReason = null,
    DateTimeOffset? DecisionAt = null, string? DecisionReason = null)
{
    internal RentalRequestStatus RequestStatus => RentalRequestStatusParser.Parse(Status);
    public bool NeedsMoreInformation => RequestStatus == RentalRequestStatus.NeedsMoreInformation;
}

public sealed record RentalConfirmationPage(IReadOnlyList<RentalConfirmation> Items, string? NextCursor);

public sealed record RentalWorkspacePage<T>(IReadOnlyList<T> Items, string? NextCursor);
public sealed record RentalInboxItem(string Id, string Kind, Guid RequestId, int SubmissionVersion,
    DateTimeOffset CreatedAt, DateTimeOffset? ReadAt);
public sealed record RentalReview(Guid RequestId, RentalRoom Room, DateOnly MoveInDate, DateTimeOffset SubmittedAt,
    string Status, int SubmissionVersion, string? TenantName, RentalContract? Contract = null)
{
    internal RentalRequestStatus RequestStatus => RentalRequestStatusParser.Parse(Status);
}
public sealed record RentalDecision(int ExpectedSubmissionVersion, string Decision, string? Reason);
public sealed record RentalUnreadCount(int Count);
public sealed record RentalUpload(string FileName, string MediaType, byte[] Data)
{
    public const int MaxBytes = 5 * 1024 * 1024;
}

public sealed record RentalSubmission(
    Guid Key, Guid? RequestId, string? RoomId, DateOnly MoveInDate, int? ExpectedVersion, RentalUpload? Upload,
    Guid? SessionUserId = null, long SessionEpoch = 0);
