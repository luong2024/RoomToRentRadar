namespace RoomToRentRadar.Application.Ports.Outbound;

public sealed record RentalConfirmationCallWork(Guid RequestId, int SubmissionVersion);

public sealed record RentalConfirmationCallLease(
    string Id, Guid UserId, RentalConfirmationCallWork Work, DateTimeOffset ExpiresAt, string ETag);

public interface IRentalConfirmationCallQueue
{
    Task<RentalConfirmationCallLease?> ClaimNextAsync(CancellationToken cancellationToken);
}
