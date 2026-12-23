namespace RoomToRentRadar.Domain.Exceptions;

public sealed class InspectionChecklistDomainException : DomainException
{
    public InspectionChecklistDomainException(string message)
        : base(message)
    {
    }
}
