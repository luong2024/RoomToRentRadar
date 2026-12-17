namespace RoomToRentRadar.Ports.Outbound.Repositories;

/// <summary>
/// Focused read port for notifying active, non-locked Admin users when a payment requires review
/// (BR-PAY-11, BR-PAY-14). Keeps admin-recipient lookup out of the payment repositories.
/// </summary>
public interface IPaymentAdminRecipientRepository
{
    Task<IReadOnlyList<string>> ListActiveAdminUserIdsAsync(CancellationToken ct = default);
}
