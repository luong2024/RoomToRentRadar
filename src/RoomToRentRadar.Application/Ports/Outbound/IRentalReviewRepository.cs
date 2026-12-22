namespace RoomToRentRadar.Application.Ports.Outbound;

public sealed record RentalInboxItem(
    string Id, string Kind, Guid RequestId, int SubmissionVersion, DateTimeOffset CreatedAt, DateTimeOffset? ReadAt)
{
    public const string ReviewRequested = "rentalReviewRequested";
    public const string DecisionRecorded = "rentalDecisionRecorded";
}

public sealed record RentalWorkspacePage<T>(IReadOnlyList<T> Items, string? NextCursor);

public interface IRentalReviewRepository
{
    Task<StoredRentalConfirmation?> FindReviewAsync(Guid reviewer, Guid requestId, IReadOnlyList<string> rooms, CancellationToken token);
    Task<RentalWorkspacePage<StoredRentalConfirmation>> ListReviewsAsync(Guid reviewer, IReadOnlyList<string> rooms, string? cursor, CancellationToken token);
    Task<bool> SaveDecisionAsync(StoredRentalConfirmation previous, Domain.Entities.RentalConfirmationRequest decided, CancellationToken token);
    Task<RentalWorkspacePage<StoredRentalConfirmation>> ListAssignmentCandidatesAsync(string? cursor, CancellationToken token);
    Task<bool> SaveAssignmentAsync(StoredRentalConfirmation previous, Domain.Entities.RentalConfirmationRequest reassigned, DateTimeOffset now, CancellationToken token);
    Task<RentalWorkspacePage<RentalInboxItem>> ListInboxAsync(Guid recipient, IReadOnlyList<string>? rooms, string? cursor, CancellationToken token);
    Task<int> CountUnreadAsync(Guid recipient, IReadOnlyList<string>? rooms, CancellationToken token);
    Task<bool> MarkReadAsync(Guid recipient, IReadOnlyList<string>? rooms, string id, DateTimeOffset now, CancellationToken token);
}
