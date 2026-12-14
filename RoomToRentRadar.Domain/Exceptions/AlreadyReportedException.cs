namespace RoomToRentRadar.Domain.Exceptions;

/// <summary>
/// Raised when a user attempts to file a second <c>Open</c> report for the same listing
/// (BR-RPT-02, UC-15 E1). Maps to HTTP 409 <c>ALREADY_REPORTED</c>.
/// </summary>
public sealed class AlreadyReportedException : Exception
{
    public AlreadyReportedException(string message = "You have already reported this listing.")
        : base(message)
    {
    }
}
