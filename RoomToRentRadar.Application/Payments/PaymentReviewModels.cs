using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;

namespace RoomToRentRadar.Application.Payments;

internal sealed record ReviewResolutionOutcome(
    VersionedPaymentResult<AdminPaymentOrderDetailDto> Result,
    string OrderId,
    string PayerUserId,
    PaymentOrderStatus Status,
    PaymentReviewReasonCode? ReviewReason,
    string PayerLanguage,
    string? LandlordUserId,
    string? LandlordLanguage,
    (string Title, string Body)? PayerSuccessText,
    (string Title, string Body)? LandlordSuccessText);
