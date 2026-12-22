namespace RoomToRentRadar.Domain.Enums;

public enum PaymentWebhookProcessingStatus
{
    Received = 1,
    Applied = 2,
    DuplicateIgnored = 3,
    NeedsReview = 4,
    RejectedAuth = 5,
    UnmatchedOrder = 6
}
