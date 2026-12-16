namespace RoomToRentRadar.Domain.Exceptions;

public class AiProviderUnavailableException : Exception
{
    public AiProviderUnavailableException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
