using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.Ports.Outbound;

public sealed record StoredRentalConfirmation(RentalConfirmationRequest Request, string ETag);
public sealed record RentalSubmission(
    string Id, string Fingerprint, string? BlobKey, string ETag, RentalConfirmationRequest? Result, bool CanRetry);

public interface IRentalConfirmationRepository
{
    Task<StoredRentalConfirmation?> FindAsync(Guid userId, Guid requestId, CancellationToken cancellationToken);
    Task<IReadOnlyList<RentalConfirmationRequest>> ListAsync(
        Guid userId, long? beforeCreatedAt, string? beforeId, int limit, CancellationToken cancellationToken);
    Task<RentalSubmission?> FindSubmissionAsync(Guid userId, string id, CancellationToken cancellationToken);
    Task<RentalConfirmationRequest?> CloseSubmissionAsync(Guid userId, string id, CancellationToken cancellationToken);
    Task<RentalSubmission> ReserveAsync(
        Guid userId, string id, string fingerprint, string? blobKey, DateTimeOffset expiresAt,
        CancellationToken cancellationToken);
    Task<bool> CommitAsync(
        RentalSubmission submission, RentalConfirmationRequest request, StoredRentalConfirmation? previous,
        CancellationToken cancellationToken);
    Task AbandonAsync(Guid userId, RentalSubmission submission, CancellationToken cancellationToken);
}
