namespace RoomToRentRadar.Domain.Exceptions;

public class PaymentLaunchTokenInvalidException : Exception
{
    private const string DefaultMessage = "The payment checkout launch token is invalid or has expired.";

    public string ErrorCode => "PAYMENT_LAUNCH_TOKEN_INVALID";

    public PaymentLaunchTokenInvalidException(string? message = null)
        : base(message ?? DefaultMessage)
    {
    }
}
