using System.Threading.Channels;
using RoomToRentRadar.Domain.Events;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadar.Infrastructure.Adapters.Events;

/// <summary>
/// In-process channel carrying <see cref="ListingPublished"/> domain events to <c>AlertMatcherService</c> (ADR-010).
/// </summary>
public sealed class ChannelDomainEventPublisher : IDomainEventPublisher, IDomainEventChannel
{
    private readonly Channel<ListingPublished> _channel = Channel.CreateUnbounded<ListingPublished>(
        new UnboundedChannelOptions
        {
            SingleReader = false,
            SingleWriter = false
        });

    public async Task PublishListingPublishedAsync(ListingPublished domainEvent, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        await _channel.Writer.WriteAsync(domainEvent, ct).ConfigureAwait(false);
    }

    public IAsyncEnumerable<ListingPublished> ReadAllListingPublishedAsync(CancellationToken ct = default) =>
        _channel.Reader.ReadAllAsync(ct);
}
