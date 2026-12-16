namespace RoomToRentRadar.Domain.Exceptions;

/// <summary>Raised when a pending AI action has already been confirmed, cancelled, or expired (anti-replay, BR-AI-02).</summary>
public class AiActionAlreadyResolvedException : Exception
{
    public AiActionAlreadyResolvedException(string message) : base(message)
    {
    }
}
