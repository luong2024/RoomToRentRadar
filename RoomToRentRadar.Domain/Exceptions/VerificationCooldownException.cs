namespace RoomToRentRadar.Domain.Exceptions;

public sealed class VerificationCooldownException : Exception
{
    public int RetryAfterSeconds { get; }

    public VerificationCooldownException(int retryAfterSeconds)
        : base($"Please wait {retryAfterSeconds} seconds before requesting another verification code.")
    {
        RetryAfterSeconds = Math.Max(1, retryAfterSeconds);
    }
}
