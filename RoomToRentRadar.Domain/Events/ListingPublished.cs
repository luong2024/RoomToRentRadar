namespace RoomToRentRadar.Domain.Events;

/// <summary>
/// Raised the first time a listing becomes publicly <c>Available</c>: on a successful direct create by
/// a verified landlord, or on the legacy first Admin approval of a pre-existing pending row
/// (<c>BR-ALR-02</c>, ADR-010/011).
/// </summary>
public sealed record ListingPublished(string RoomId, DateTime PublishedAtUtc);
