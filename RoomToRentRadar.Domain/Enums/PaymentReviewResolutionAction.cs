namespace RoomToRentRadar.Domain.Enums;

/// <summary>BR-PAY-14: Admin actions for resolving a <c>RequiresReview</c> payment order.</summary>
public enum PaymentReviewResolutionAction
{
    ConfirmSucceeded = 1,
    ResolveOffline = 2
}
