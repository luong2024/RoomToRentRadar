namespace RoomToRentRadar.Domain.Exceptions;

public class AiActionNotFoundException : Exception
{
    public AiActionNotFoundException(string message) : base(message)
    {
    }
}
