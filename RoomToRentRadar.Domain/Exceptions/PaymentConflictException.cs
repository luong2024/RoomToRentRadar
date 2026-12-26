namespace RoomToRentRadar.Domain.Exceptions;

public class PaymentConflictException : Exception
{
    public string ErrorCode { get; }

    public PaymentConflictException(string message, string errorCode = "PAYMENT_INVALID_STATE")
        : base(message)
    {
        ErrorCode = errorCode;
    }
}
