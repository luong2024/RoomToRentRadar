namespace RoomToRentRadar.Domain.Exceptions;

/// <summary>Raised when the upstream LLM provider rejects a request due to quota or rate limits (BR-AI-04, US17 AC5).</summary>
public class AiQuotaExceededException : Exception
{
    public AiQuotaExceededException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
