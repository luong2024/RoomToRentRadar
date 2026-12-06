using System.Diagnostics.CodeAnalysis;

namespace RoomToRentRadar.Services.Payments;

public sealed record SePayCheckoutSession(
    Uri CheckoutUrl,
    IReadOnlyDictionary<string, string> CheckoutFields);

public interface ISePayCheckoutStore
{
    void Set(Guid bookingId, SePayCheckoutSession session);

    bool TryGet(Guid bookingId, [MaybeNullWhen(false)] out SePayCheckoutSession session);

    void Remove(Guid bookingId);
}
