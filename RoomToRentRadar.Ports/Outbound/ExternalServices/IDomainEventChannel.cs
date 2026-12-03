using RoomToRentRadar.Domain.Events;

namespace RoomToRentRadar.Ports.Outbound.ExternalServices;

/// <summary>In-process event stream consumed by <c>AlertMatcherService</c> (ADR-010).</summary>
public interface IDomainEventChannel
{
    IAsyncEnumerable<ListingPublished> ReadAllListingPublishedAsync(CancellationToken ct = default);
}
