namespace RoomToRentRadar.Domain.Exceptions;

public class AiActionAlreadyResolvedException : Exception
{
    public AiActionAlreadyResolvedException(string message) : base(message)
    {
    }
}
