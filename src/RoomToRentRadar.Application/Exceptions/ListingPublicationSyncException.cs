namespace RoomToRentRadar.Application.Exceptions;

/// <summary>
/// Thrown when the authoritative Room state has been persisted, but public listing projection
/// or cache synchronization could not be confirmed immediately (HTTP 503 Service Unavailable).
/// Callers may safely retry publishing without re-uploading images or duplicating the room.
/// </summary>
public sealed class ListingPublicationSyncException : Exception
{
    public string ListingId { get; }

    public ListingPublicationSyncException(string listingId, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        ListingId = listingId;
    }
}
