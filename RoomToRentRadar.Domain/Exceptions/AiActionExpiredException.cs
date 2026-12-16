namespace RoomToRentRadar.Domain.Exceptions;

/// <summary>Raised when a user attempts to confirm a pending AI action after its TTL has elapsed (BR-AI-02).</summary>
public class AiActionExpiredException : Exception
{
    public AiActionExpiredException(string message) : base(message)
    {
    }
}
