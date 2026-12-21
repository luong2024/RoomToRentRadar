using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Ports.Contracts.Requests.Payments;

public sealed record ResolvePaymentReviewRequest(
    PaymentReviewResolutionAction Action,
    string? Note = null);
