namespace RoomToRentRadar.Ports.Inbound;

public interface IPaymentExpiryUseCase
{
    /// <summary>Expires holds whose payment is still pending; returns how many bookings expired.</summary>
    Task<int> ExpireDueAsync(DateTime utcNow, CancellationToken cancellationToken);
}
