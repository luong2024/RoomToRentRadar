using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.UseCases.RentalConfirmations;

public sealed class RentalAssignmentReconciler(IRentalReviewRepository repository, RentalReviewerResolver reviewers, TimeProvider clock)
{
    public async Task<string?> ReconcilePageAsync(string? cursor, CancellationToken token)
    {
        var page = await repository.ListAssignmentCandidatesAsync(cursor, token);
        foreach (var stored in page.Items)
        {
            var request = stored.Request;
            if (request.Status is not (RentalConfirmationRequest.PendingConfirmation or RentalConfirmationRequest.AwaitingAssignment))
                continue;
            var route = await reviewers.ResolveAsync(request.Room.RoomId, token);
            var updated = request.AssignReviewer(route?.LandlordUserId, route?.UnitLabel);
            if (updated != request)
                await repository.SaveAssignmentAsync(stored, updated, clock.GetUtcNow(), token);
        }

        return page.NextCursor;
    }
}
