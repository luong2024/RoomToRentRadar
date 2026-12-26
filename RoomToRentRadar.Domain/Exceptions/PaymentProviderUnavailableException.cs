namespace RoomToRentRadar.Domain.Exceptions;

public class PaymentProviderUnavailableException : Exception
{
    private const string DefaultMessage = "The payment provider is currently unavailable.";

    public string ErrorCode => "PAYMENT_PROVIDER_UNAVAILABLE";

    public PaymentProviderUnavailableException(string? message = null, Exception? innerException = null)
        : base(message ?? DefaultMessage, innerException)
    {
    }
}
