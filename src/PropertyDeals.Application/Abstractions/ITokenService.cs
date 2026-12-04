using PropertyDeals.Domain.Enums;

namespace PropertyDeals.Application.Abstractions;

public interface ITokenService
{
    AccessToken CreateAccessToken(int userId, RolesEnum role);
    string GenerateRefreshToken();
    string HashRefreshToken(string refreshToken);

    TimeSpan RefreshTokenLifetime { get; }
}

public sealed record AccessToken(string Token, DateTime ExpiresOnUtc);
