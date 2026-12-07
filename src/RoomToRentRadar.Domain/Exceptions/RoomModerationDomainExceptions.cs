namespace RoomToRentRadar.Domain.Exceptions;

/// <summary>
/// Thrown when a room moderation business rule or invariant is violated.
/// </summary>
public class RoomModerationDomainException : DomainException
{
    public RoomModerationDomainException(string message)
        : base(message)
    {
    }

    public RoomModerationDomainException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Thrown when attempting an invalid state transition during room moderation (e.g., approving an already approved or rejected room).
/// </summary>
public sealed class InvalidRoomModerationTransitionException : RoomModerationDomainException
{
    public InvalidRoomModerationTransitionException(string message)
        : base(message)
    {
    }
}
