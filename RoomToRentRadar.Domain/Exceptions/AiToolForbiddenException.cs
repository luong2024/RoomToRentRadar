namespace RoomToRentRadar.Domain.Exceptions;

/// <summary>Raised when a user or LLM attempts to invoke an AI tool or action outside the caller's role or ownership (BR-AI-01, BR-AI-02).</summary>
public class AiToolForbiddenException : Exception
{
    public AiToolForbiddenException(string message) : base(message)
    {
    }
}
