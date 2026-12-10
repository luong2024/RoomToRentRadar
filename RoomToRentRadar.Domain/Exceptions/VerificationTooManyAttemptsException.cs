namespace RoomToRentRadar.Domain.Exceptions;

public sealed class VerificationTooManyAttemptsException : Exception
{
    public VerificationTooManyAttemptsException(string message = "Too many invalid verification attempts. Please request a new code.")
        : base(message)
    {
    }
}
