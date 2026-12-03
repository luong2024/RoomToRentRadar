using RoomToRentRadar.Domain.Events;

namespace RoomToRentRadar.Ports.Outbound.ExternalServices;

/// <summary>Publishes in-process domain events (ADR-010, <c>system-architecture.md</c> §6.3).</summary>
public interface IDomainEventPublisher
{
    Task PublishListingPublishedAsync(ListingPublished domainEvent, CancellationToken ct = default);
}
