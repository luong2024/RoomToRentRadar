namespace RoomToRentRadar.Domain.Exceptions;

/// <summary>BR-PAY-07 / BR-PAY-14: illegal payment state transition - mapped to HTTP 409.</summary>
public class PaymentConflictException : Exception
{
    public string ErrorCode { get; }

    public PaymentConflictException(string message, string errorCode = "PAYMENT_INVALID_STATE")
        : base(message)
    {
        ErrorCode = errorCode;
    }
}
