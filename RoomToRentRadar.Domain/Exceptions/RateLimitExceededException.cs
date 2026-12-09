namespace RoomToRentRadar.Domain.Exceptions;

/// <summary>
/// Raised when a domain/application rate quota is exceeded (e.g. BR-RPT-02 daily 10-report cap,
/// UC-15 E3). Maps to HTTP 429 <c>RATE_LIMITED</c>.
/// </summary>
public sealed class RateLimitExceededException : Exception
{
    public RateLimitExceededException(string message = "Rate limit exceeded. Please try again later.")
        : base(message)
    {
    }
}
