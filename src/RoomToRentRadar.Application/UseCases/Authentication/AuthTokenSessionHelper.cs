using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Application.UseCases.Authentication;

/// <summary>
/// Shared internal orchestration helpers for authentication session token issuance and family revocation.
/// </summary>
internal static class AuthTokenSessionHelper
{
    public static async Task<AuthenticationResult> IssueSessionAsync(
        User user,
        IRefreshTokenRepository refreshTokenRepository,
        ITokenService tokenService,
        IUnitOfWork unitOfWork,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken)
    {
        var accessToken = tokenService.GenerateAccessToken(user, utcNow);
        var refreshToken = tokenService.GenerateRefreshToken(utcNow);

        var refreshTokenEntity = RefreshToken.Create(
            user.Id,
            refreshToken.TokenHash,
            Guid.NewGuid(),
            utcNow,
            refreshToken.ExpiresAt);

        await refreshTokenRepository.AddAsync(refreshTokenEntity, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return MapToAuthenticationResult(user, accessToken, refreshToken.RawToken, refreshToken.ExpiresAt);
    }

    public static AuthenticationResult MapToAuthenticationResult(
        User user,
        GeneratedAccessToken accessToken,
        string rawRefreshToken,
        DateTimeOffset refreshTokenExpiresAt) =>
        new(
            user.Id,
            user.Email.Value,
            user.Role.ToRoleName(),
            accessToken.Token,
            accessToken.ExpiresAt,
            rawRefreshToken,
            refreshTokenExpiresAt);

    public static async Task RevokeTokenFamilyAsync(
        Guid tokenFamily,
        string reason,
        IRefreshTokenRepository refreshTokenRepository,
        IUnitOfWork unitOfWork,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken,
        RefreshToken? knownToken = null)
    {
        var familyTokens = await refreshTokenRepository.GetByFamilyAsync(tokenFamily, cancellationToken);
        var anyUpdated = false;

        if (knownToken is not null && !knownToken.IsRevoked)
        {
            knownToken.Revoke(utcNow, reason);
            refreshTokenRepository.Update(knownToken);
            anyUpdated = true;
        }

        foreach (var familyToken in familyTokens)
        {
            if (!familyToken.IsRevoked)
            {
                familyToken.Revoke(utcNow, reason);
                refreshTokenRepository.Update(familyToken);
                anyUpdated = true;
            }
        }

        if (anyUpdated)
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
    }
}
