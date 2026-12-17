namespace RoomToRentRadar.Domain.Exceptions;

/// <summary>BR-PAY-05: checkout launcher token is unknown, expired or non-launchable - mapped to HTTP 404.</summary>
public class PaymentLaunchTokenInvalidException : Exception
{
    private const string DefaultMessage = "The payment checkout launch token is invalid or has expired.";

    public string ErrorCode => "PAYMENT_LAUNCH_TOKEN_INVALID";

    public PaymentLaunchTokenInvalidException(string? message = null)
        : base(message ?? DefaultMessage)
    {
    }
}
