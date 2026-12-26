namespace RoomToRentRadar.Domain.Exceptions;

public abstract class NotificationDomainException : DomainException
{
    protected NotificationDomainException(string message)
        : base(message)
    {
    }
}

public sealed class InvalidPushDeviceException : NotificationDomainException
{
    public InvalidPushDeviceException(string message)
        : base(message)
    {
    }
}

public sealed class InvalidNotificationSettingsException : NotificationDomainException
{
    public InvalidNotificationSettingsException(string message)
        : base(message)
    {
    }
}
