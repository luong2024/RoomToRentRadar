using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Auth;

// BR-AUTH-09 (T13.10): single-action inbound port for email OTP verification.
public interface IVerifyEmailUseCase
{
    Task<AuthTokensDto> ExecuteAsync(VerifyEmailRequest request, CancellationToken ct = default);
}
