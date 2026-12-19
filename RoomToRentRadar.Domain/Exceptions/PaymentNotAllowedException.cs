namespace RoomToRentRadar.Domain.Exceptions;

/// <summary>BR-PAY-01: authenticated payer is not eligible (Landlord role) - mapped to HTTP 403.</summary>
public class PaymentNotAllowedException : Exception
{
    private const string DefaultMessage = "This account is not allowed to create or manage room-deposit payments.";

    public string ErrorCode => "PAYMENT_NOT_ALLOWED";

    public PaymentNotAllowedException(string? message = null)
        : base(message ?? DefaultMessage)
    {
    }
}
