using RoomToRentRadar.Application.Mappers;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadar.Application.UseCases.Auth;

/// <summary>
/// Shared token-pair issuance and DTO projection for authentication use cases (DRY).
/// </summary>
internal static class AuthTokenSessionIssuer
{
    public static AuthTokensDto Issue(
        User user,
        IJwtTokenServicePort jwtTokenService,
        DateTime utcNow)
    {
        var accessToken = jwtTokenService.GenerateAccessToken(user, utcNow);
        var rawRefreshToken = jwtTokenService.GenerateRawRefreshToken();
        var refreshTokenHash = jwtTokenService.ComputeTokenHash(rawRefreshToken);
        var refreshSession = user.IssueRefreshToken(
            refreshTokenHash,
            accessToken.JwtId,
            utcNow,
            jwtTokenService.RefreshTokenLifetime);

        return new AuthTokensDto(
            AccessToken: accessToken.Token,
            RefreshToken: rawRefreshToken,
            AccessTokenExpiresAtUtc: accessToken.ExpiresAtUtc,
            RefreshTokenExpiresAtUtc: refreshSession.ExpiresAtUtc,
            User: UserMapper.ToProfileDto(user));
    }
}
