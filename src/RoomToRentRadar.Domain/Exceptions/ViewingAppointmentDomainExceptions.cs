namespace RoomToRentRadar.Domain.Exceptions;

/// <summary>
/// Base exception for viewing appointment domain rule violations (US16).
/// </summary>
public abstract class ViewingAppointmentDomainException : DomainException
{
    protected ViewingAppointmentDomainException(string message)
        : base(message)
    {
    }
}

public sealed class ViewingValidationException : ViewingAppointmentDomainException
{
    public ViewingValidationException(string message)
        : base(message)
    {
    }
}

public sealed class ViewingPastTimeException : ViewingAppointmentDomainException
{
    public ViewingPastTimeException(string message)
        : base(message)
    {
    }
}

public sealed class ViewingSlotConflictException : ViewingAppointmentDomainException
{
    public ViewingSlotConflictException(string message)
        : base(message)
    {
    }
}

public sealed class InvalidViewingStatusTransitionException : ViewingAppointmentDomainException
{
    public InvalidViewingStatusTransitionException(string message)
        : base(message)
    {
    }
}

public sealed class ViewingCancellationExpiredException : ViewingAppointmentDomainException
{
    public ViewingCancellationExpiredException(string message)
        : base(message)
    {
    }
}

public sealed class ViewingAccessForbiddenException : ViewingAppointmentDomainException
{
    public ViewingAccessForbiddenException(string message)
        : base(message)
    {
    }
}
