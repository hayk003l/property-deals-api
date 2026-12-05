using PropertyDeals.Application.Abstractions;
using PropertyDeals.Domain.Entities;
using PropertyDeals.Domain.Enums;

namespace PropertyDeals.Application.Auth;

internal static class AuthTokens
{
    public static (AuthResponse Response, string RefreshTokenHash) Issue(
        ITokenService tokenService,
        IAppDbContext dbContext,
        int userId,
        RolesEnum role,
        Guid familyId,
        DateTime utcNow)
    {
        var accessToken = tokenService.CreateAccessToken(userId, role);
        var refreshToken = tokenService.GenerateRefreshToken();
        var refreshTokenHash = tokenService.HashRefreshToken(refreshToken);

        var refreshTokenEntity = RefreshToken.Create(userId, refreshTokenHash, familyId, utcNow, tokenService.RefreshTokenLifetime);
        dbContext.RefreshTokens.Add(refreshTokenEntity);

        var response = new AuthResponse(accessToken.Token, accessToken.ExpiresOnUtc, refreshToken, refreshTokenEntity.ExpiresOnUtc);

        return (response, refreshTokenHash);
    }
}
