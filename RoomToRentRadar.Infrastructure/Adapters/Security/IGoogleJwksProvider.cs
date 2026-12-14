using Microsoft.IdentityModel.Tokens;

namespace RoomToRentRadar.Infrastructure.Adapters.Security;

public interface IGoogleJwksProvider
{
    Task<IReadOnlyCollection<SecurityKey>> GetSigningKeysAsync(bool forceRefresh = false, CancellationToken ct = default);
}
