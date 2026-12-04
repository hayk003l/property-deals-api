namespace PropertyDeals.Application.Auth;

public sealed record AuthResponse(
    string AccessToken,
    DateTime AccessTokenExpiresOnUtc,
    string RefreshToken,
    DateTime RefreshTokenExpiresOnUtc);
