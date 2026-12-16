using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.UseCases.RentalConfirmations;

public enum RentalCallPreparationStatus
{
    Ready,
    MissingContact,
    IncompleteDetails,
    InactiveWork
}

public sealed record RentalConfirmationCallDetails(
    string RoomId, string PropertyId, string? BuildingId, string UnitLabel,
    string TenantName, DateOnly MoveInDate, RentalProviderContact Contact);

public sealed record RentalCallPreparation(
    RentalCallPreparationStatus Status, RentalConfirmationCallDetails? Details = null);

public sealed class PrepareRentalConfirmationCall(
    IRentalConfirmationRepository requests,
    IRentalProviderContactDirectory contacts,
    IUserProfileRepository profiles,
    TimeProvider clock)
{
    public async Task<RentalCallPreparation> ExecuteAsync(
        RentalConfirmationCallLease lease, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (lease.ExpiresAt <= clock.GetUtcNow())
            return new(RentalCallPreparationStatus.InactiveWork);

        var request = (await requests.FindAsync(lease.UserId, lease.Work.RequestId, cancellationToken))?.Request;
        if (request is null || request.SubmissionVersion != lease.Work.SubmissionVersion ||
            request.Status != RentalConfirmationRequest.PendingConfirmation)
            return new(RentalCallPreparationStatus.InactiveWork);

        var route = contacts.FindByRoomId(request.Room.RoomId);
        if (route?.Contact is null)
            return new(RentalCallPreparationStatus.MissingContact);
        if (string.IsNullOrWhiteSpace(route.UnitLabel))
            return new(RentalCallPreparationStatus.IncompleteDetails);

        var tenant = await profiles.GetByUserIdAsync(request.UserId, cancellationToken);
        if (lease.ExpiresAt <= clock.GetUtcNow())
            return new(RentalCallPreparationStatus.InactiveWork);
        if (string.IsNullOrWhiteSpace(tenant?.FullName))
            return new(RentalCallPreparationStatus.IncompleteDetails);

        return new(RentalCallPreparationStatus.Ready, new(
            request.Room.RoomId, route.PropertyId, route.BuildingId, route.UnitLabel,
            tenant.FullName.Trim(), request.MoveInDate, route.Contact));
    }
}
