namespace RoomToRentRadar.Domain.Exceptions;

public sealed class EmailNotVerifiedException : Exception
{
    public EmailNotVerifiedException(string message = "Please verify your email address before signing in.")
        : base(message)
    {
    }
}
