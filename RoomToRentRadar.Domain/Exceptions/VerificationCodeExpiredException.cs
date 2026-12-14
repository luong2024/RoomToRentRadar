namespace RoomToRentRadar.Domain.Exceptions;

public sealed class VerificationCodeExpiredException : Exception
{
    public VerificationCodeExpiredException(string message = "The verification code has expired.")
        : base(message)
    {
    }
}
