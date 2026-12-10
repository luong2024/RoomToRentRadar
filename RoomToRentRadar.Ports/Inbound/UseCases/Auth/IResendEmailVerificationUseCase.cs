using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Auth;

// BR-AUTH-09 (T13.10): single-action inbound port for resending an email verification OTP.
public interface IResendEmailVerificationUseCase
{
    Task<ResendVerificationResultDto> ExecuteAsync(ResendEmailVerificationRequest request, CancellationToken ct = default);
}
