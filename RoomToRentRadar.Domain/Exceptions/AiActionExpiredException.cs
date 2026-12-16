namespace RoomToRentRadar.Domain.Exceptions;

public class AiActionExpiredException : Exception
{
    public AiActionExpiredException(string message) : base(message)
    {
    }
}
