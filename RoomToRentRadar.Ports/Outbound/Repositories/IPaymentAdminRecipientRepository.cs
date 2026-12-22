namespace RoomToRentRadar.Ports.Outbound.Repositories;

public interface IPaymentAdminRecipientRepository
{
    Task<IReadOnlyList<string>> ListActiveAdminUserIdsAsync(CancellationToken ct = default);
}
