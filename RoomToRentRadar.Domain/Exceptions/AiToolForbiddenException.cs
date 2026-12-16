namespace RoomToRentRadar.Domain.Exceptions;

public class AiToolForbiddenException : Exception
{
    public AiToolForbiddenException(string message) : base(message)
    {
    }
}
