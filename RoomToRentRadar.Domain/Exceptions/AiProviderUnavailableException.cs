namespace RoomToRentRadar.Domain.Exceptions;

/// <summary>Raised when the configured LLM provider is unreachable, times out, or returns an unexpected upstream failure (BR-AI-04).</summary>
public class AiProviderUnavailableException : Exception
{
    public AiProviderUnavailableException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
