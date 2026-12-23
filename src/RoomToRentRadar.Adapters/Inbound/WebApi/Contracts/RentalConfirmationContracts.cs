using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;

public sealed record RentalConfirmationRoomResponse(string RoomId, string Title, string? DisplayAddress, string? UnitLabel);
public sealed record RentalContractResponse(string MediaType, int SizeBytes);

public sealed record RentalConfirmationResponse(
    Guid RequestId, RentalConfirmationRoomResponse Room, DateOnly MoveInDate, DateTimeOffset CreatedAt,
    DateTimeOffset SubmittedAt, string Status, int SubmissionVersion, RentalContractResponse Contract,
    string? NeedsMoreInformationReason = null, DateTimeOffset? DecisionAt = null, string? DecisionReason = null)
{
    public static RentalConfirmationResponse From(RentalConfirmationRequest request) =>
        new(request.RequestId, new(request.Room.RoomId, request.Room.Title, request.Room.DisplayAddress, request.UnitLabel),
            request.MoveInDate, request.CreatedAt, request.SubmittedAt, request.Status, request.SubmissionVersion,
            new(request.Contract.MediaType, request.Contract.SizeBytes),
            request.Status == RentalConfirmationRequest.NeedsMoreInformation ? request.DecisionReason : null,
            request.DecisionAt, request.DecisionReason);
}

public sealed record RentalConfirmationPageResponse(
    IReadOnlyList<RentalConfirmationResponse> Items, string? NextCursor);

public sealed record RentalReviewResponse(
    Guid RequestId, RentalConfirmationRoomResponse Room, DateOnly MoveInDate, DateTimeOffset SubmittedAt,
    string Status, int SubmissionVersion, string? TenantName = null, RentalContractResponse? Contract = null)
{
    public static RentalReviewResponse From(RentalConfirmationRequest request, string? tenantName = null) =>
        new(request.RequestId, new(request.Room.RoomId, request.Room.Title, request.Room.DisplayAddress, request.UnitLabel),
            request.MoveInDate, request.SubmittedAt, request.Status, request.SubmissionVersion, tenantName,
            request.Status == RentalConfirmationRequest.PendingConfirmation && request.ReviewerId is not null
                ? new(request.Contract.MediaType, request.Contract.SizeBytes) : null);
}

public sealed record RentalDecisionInput(int ExpectedSubmissionVersion, string? Decision, string? Reason);
