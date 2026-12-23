namespace RoomToRentRadar.Domain.Exceptions;

/// <summary>
/// Thrown when a listing domain invariant or value object validation rule is violated.
/// </summary>
public sealed class ListingDomainException : DomainException
{
    public string FieldName { get; }

    public ListingDomainException(string fieldName, string message)
        : base(message)
    {
        FieldName = string.IsNullOrWhiteSpace(fieldName) ? "listing" : fieldName;
    }
}
