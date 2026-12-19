namespace RoomToRentRadar.Domain.Enums;

/// <summary>BR-PAY-09..11: append-only processing outcome of a provider webhook event.</summary>
public enum PaymentWebhookProcessingStatus
{
    Received = 1,
    Applied = 2,
    DuplicateIgnored = 3,
    NeedsReview = 4,
    RejectedAuth = 5,
    UnmatchedOrder = 6
}
