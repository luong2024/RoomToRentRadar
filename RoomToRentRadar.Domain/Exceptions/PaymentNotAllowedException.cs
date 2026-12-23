namespace RoomToRentRadar.Domain.Exceptions;

public class PaymentNotAllowedException : Exception
{
    private const string DefaultMessage = "This account is not allowed to create or manage room-deposit payments.";

    public string ErrorCode => "PAYMENT_NOT_ALLOWED";

    public PaymentNotAllowedException(string? message = null)
        : base(message ?? DefaultMessage)
    {
    }
}
