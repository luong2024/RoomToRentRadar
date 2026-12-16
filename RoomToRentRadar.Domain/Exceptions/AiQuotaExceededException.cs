namespace RoomToRentRadar.Domain.Exceptions;

public class AiQuotaExceededException : Exception
{
    public AiQuotaExceededException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
