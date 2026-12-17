namespace RoomToRentRadar.Domain.Exceptions;

/// <summary>BR-PAY-08 / BR-PAY-12: provider order-detail lookup unavailable - mapped to HTTP 503.</summary>
public class PaymentProviderUnavailableException : Exception
{
    private const string DefaultMessage = "The payment provider is currently unavailable.";

    public string ErrorCode => "PAYMENT_PROVIDER_UNAVAILABLE";

    public PaymentProviderUnavailableException(string? message = null, Exception? innerException = null)
        : base(message ?? DefaultMessage, innerException)
    {
    }
}
