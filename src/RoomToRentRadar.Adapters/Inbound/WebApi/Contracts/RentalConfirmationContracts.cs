using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;

public sealed record RentalConfirmationRoomResponse(string RoomId, string Title, string? DisplayAddress, string? UnitLabel);
public sealed record RentalContractResponse(string MediaType, int SizeBytes);

public sealed record RentalConfirmationResponse(
    Guid RequestId, RentalConfirmationRoomResponse Room, DateOnly MoveInDate, DateTimeOffset CreatedAt,
    DateTimeOffset SubmittedAt, string Status, int SubmissionVersion, RentalContractResponse Contract)
{
    public static RentalConfirmationResponse From(RentalConfirmationRequest request) =>
        new(request.RequestId, new(request.Room.RoomId, request.Room.Title, request.Room.DisplayAddress, null),
            request.MoveInDate, request.CreatedAt, request.SubmittedAt, request.Status, request.SubmissionVersion,
            new(request.Contract.MediaType, request.Contract.SizeBytes));
}

public sealed record RentalConfirmationPageResponse(
    IReadOnlyList<RentalConfirmationResponse> Items, string? NextCursor);
