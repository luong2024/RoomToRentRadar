using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Application.UseCases.RentalConfirmations;

public sealed class RentalReviewService(
    IRentalReviewRepository repository, IRentalProviderContactDirectory contacts, IUserReader users, TimeProvider clock,
    IRentalContractStorage contracts)
{
    public async Task<RentalWorkspacePage<StoredRentalConfirmation>> ListAsync(Guid reviewer, string? cursor, CancellationToken token) =>
        await repository.ListReviewsAsync(reviewer, await ReviewRoomsAsync(reviewer, token), ValidateCursor(cursor), token);

    public async Task<StoredRentalConfirmation> FindAsync(Guid reviewer, Guid requestId, CancellationToken token)
    {
        var rooms = await ReviewRoomsAsync(reviewer, token);
        return await repository.FindReviewAsync(reviewer, requestId, rooms, token)
            ?? throw new RentalConfirmationException(404, "request_not_found");
    }

    public async Task<(Stream Content, string MediaType)> OpenContractAsync(
        Guid reviewer, Guid requestId, int version, CancellationToken token)
    {
        if (version <= 0)
            throw new RentalConfirmationException(400, "invalid_version", "expectedSubmissionVersion");
        var current = (await FindAsync(reviewer, requestId, token)).Request;
        ValidateReviewContract(current, version);
        var stream = await contracts.OpenAsync(current.Contract.BlobKey, token);
        try
        {
            var authorized = (await FindAsync(reviewer, requestId, token)).Request;
            ValidateReviewContract(authorized, version);
            return (stream, current.Contract.MediaType);
        }
        catch
        {
            await stream.DisposeAsync();
            throw;
        }
    }

    private static void ValidateReviewContract(RentalConfirmationRequest request, int version)
    {
        ValidateVersion(request, version);
        if (request.Status != RentalConfirmationRequest.PendingConfirmation)
            throw new RentalConfirmationException(404, "contract_not_found");
    }

    public async Task<RentalConfirmationRequest> DecideAsync(
        Guid reviewer, Guid requestId, int version, string? decision, string? reason, CancellationToken token)
    {
        if (version <= 0)
            throw new RentalConfirmationException(400, "invalid_version", "expectedSubmissionVersion");

        var status = decision switch
        {
            "confirm" => RentalConfirmationRequest.Confirmed,
            "requestMoreInformation" => RentalConfirmationRequest.NeedsMoreInformation,
            "reject" => RentalConfirmationRequest.Rejected,
            _ => throw new RentalConfirmationException(400, "invalid_decision", "decision")
        };
        reason = reason?.Trim();
        if (status != RentalConfirmationRequest.Confirmed && string.IsNullOrEmpty(reason))
            throw new RentalConfirmationException(400, "required", "reason");
        if (reason?.Length > 500)
            throw new RentalConfirmationException(400, "reason_too_long", "reason");
        if (status == RentalConfirmationRequest.Confirmed)
            reason = null;

        var current = await FindAsync(reviewer, requestId, token);
        var request = current.Request;
        ValidateVersion(request, version);
        if (request.Status != RentalConfirmationRequest.PendingConfirmation)
            return ReplayDecision(request, status, reason);

        if (contacts.FindByRoomId(request.Room.RoomId)?.LandlordUserId != reviewer)
            throw new RentalConfirmationException(404, "request_not_found");
        var decided = request.Decide(status, reason, clock.GetUtcNow());
        if (await repository.SaveDecisionAsync(current, decided, token))
            return decided;

        var winner = (await FindAsync(reviewer, requestId, token)).Request;
        ValidateVersion(winner, version);
        return ReplayDecision(winner, status, reason);
    }

    public async Task<RentalWorkspacePage<RentalInboxItem>> ListInboxAsync(Guid user, bool isLandlord, string? cursor, CancellationToken token) =>
        await repository.ListInboxAsync(user, isLandlord ? await ReviewRoomsAsync(user, token) : null, ValidateCursor(cursor), token);

    public async Task<int> CountUnreadAsync(Guid user, bool isLandlord, CancellationToken token) =>
        await repository.CountUnreadAsync(user, isLandlord ? await ReviewRoomsAsync(user, token) : null, token);

    public async Task MarkReadAsync(Guid user, bool isLandlord, string id, CancellationToken token)
    {
        if (id.Length > 120 || !await repository.MarkReadAsync(
                user, isLandlord ? await ReviewRoomsAsync(user, token) : null, id, clock.GetUtcNow(), token))
            throw new RentalConfirmationException(404, "notification_not_found");
    }

    private async Task<IReadOnlyList<string>> ReviewRoomsAsync(Guid reviewer, CancellationToken token)
    {
        if (await users.GetByIdAsync(reviewer, token) is not { Role: UserRole.Landlord, IsActive: true })
            throw new RentalConfirmationException(403, "review_forbidden");
        return contacts.FindRoomIds(reviewer);
    }

    private static string? ValidateCursor(string? cursor) =>
        cursor is null || cursor.Length is > 20 and <= 150
            ? cursor : throw new RentalConfirmationException(400, "invalid_cursor", "cursor");

    private static void ValidateVersion(RentalConfirmationRequest request, int version)
    {
        if (request.SubmissionVersion != version)
            throw new RentalConfirmationException(409, "stale_version");
    }

    private static RentalConfirmationRequest ReplayDecision(RentalConfirmationRequest request, string status, string? reason) =>
        request.Status == status && request.DecisionReason == reason && request.DecisionAt.HasValue
            ? request : throw new RentalConfirmationException(409, "invalid_status");
}
