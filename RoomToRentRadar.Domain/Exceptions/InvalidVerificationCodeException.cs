namespace RoomToRentRadar.Domain.Exceptions;

public sealed class InvalidVerificationCodeException : Exception
{
    public InvalidVerificationCodeException(string message = "The verification code is invalid.")
        : base(message)
    {
    }
}
