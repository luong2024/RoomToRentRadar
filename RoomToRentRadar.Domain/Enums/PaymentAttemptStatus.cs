namespace RoomToRentRadar.Domain.Enums;

/// <summary>BR-PAY-07: lifecycle of one checkout attempt owned by a payment order.</summary>
public enum PaymentAttemptStatus
{
    Initiated = 1,
    Launched = 2,
    Succeeded = 3,
    Failed = 4,
    Expired = 5
}
