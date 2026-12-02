using System.Threading.Channels;

namespace RoomToRentRadar.Api.Services.Notifications;

/// <summary>
/// Hàng đợi bất đồng bộ nhận ID tin đăng vừa được duyệt (Verified) để worker T07.2 xử lý.
/// </summary>
public interface IVerifiedListingAlertQueue
{
    ValueTask EnqueueVerifiedListingAsync(string listingId, CancellationToken cancellationToken = default);
    ValueTask<string> DequeueAsync(CancellationToken cancellationToken);
}

public sealed class InMemoryVerifiedListingAlertQueue : IVerifiedListingAlertQueue
{
    private readonly Channel<string> _channel = Channel.CreateUnbounded<string>(new UnboundedChannelOptions
    {
        SingleReader = true,
        SingleWriter = false
    });

    public ValueTask EnqueueVerifiedListingAsync(string listingId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(listingId))
        {
            return ValueTask.CompletedTask;
        }

        return _channel.Writer.WriteAsync(listingId.Trim(), cancellationToken);
    }

    public ValueTask<string> DequeueAsync(CancellationToken cancellationToken) =>
        _channel.Reader.ReadAsync(cancellationToken);
}
