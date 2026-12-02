namespace RoomToRentRadar.Domain.Events;

/// <summary>
/// Raised when a listing first becomes <c>Available</c> upon Admin approval (<c>BR-ALR-02</c>, ADR-010).
/// </summary>
public sealed record ListingPublished(string RoomId, DateTime PublishedAtUtc);
