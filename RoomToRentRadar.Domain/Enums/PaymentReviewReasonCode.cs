namespace RoomToRentRadar.Domain.Enums;

public enum PaymentReviewReasonCode
{
    AmountMismatch = 1,
    CurrencyMismatch = 2,
    LatePayment = 3,
    RoomUnavailable = 4,
    TransactionVoid = 5,
    UnmatchedReference = 6,
    ContradictoryEvidence = 7
}
