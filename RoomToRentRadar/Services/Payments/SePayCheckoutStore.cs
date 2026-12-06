using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace RoomToRentRadar.Services.Payments;

public sealed class SePayCheckoutStore : ISePayCheckoutStore
{
    private readonly ConcurrentDictionary<Guid, SePayCheckoutSession> _sessions = new();

    public void Set(Guid bookingId, SePayCheckoutSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _sessions[bookingId] = session;
    }

    public bool TryGet(Guid bookingId, [MaybeNullWhen(false)] out SePayCheckoutSession session)
        => _sessions.TryGetValue(bookingId, out session);

    public void Remove(Guid bookingId)
        => _sessions.TryRemove(bookingId, out _);
}
