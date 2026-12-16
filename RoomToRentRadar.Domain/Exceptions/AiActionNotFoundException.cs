namespace RoomToRentRadar.Domain.Exceptions;

/// <summary>Raised when a pending AI confirmation action cannot be found (BR-AI-02).</summary>
public class AiActionNotFoundException : Exception
{
    public AiActionNotFoundException(string message) : base(message)
    {
    }
}
