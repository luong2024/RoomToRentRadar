namespace RoomToRentRadar.Api.Services.Auth;

public sealed class AuthValidationException(string message) : Exception(message);

public sealed class AuthUnauthorizedException(string message) : Exception(message);

public sealed class AuthConflictException(string message) : Exception(message);

public sealed class AuthLockedOutException(string message, TimeSpan retryAfter) : Exception(message)
{
    public TimeSpan RetryAfter { get; } = retryAfter;
}
