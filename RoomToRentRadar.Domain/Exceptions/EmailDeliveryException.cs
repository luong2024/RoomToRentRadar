namespace RoomToRentRadar.Domain.Exceptions;

public sealed class EmailDeliveryException : Exception
{
    public EmailDeliveryException(string message = "Failed to send verification email.", Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
