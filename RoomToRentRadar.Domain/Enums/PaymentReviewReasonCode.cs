namespace RoomToRentRadar.Domain.Enums;

/// <summary>BR-PAY-11 / BR-PAY-14: whitelist of reasons an order requires Admin review.</summary>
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
