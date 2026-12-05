using Microsoft.IdentityModel.JsonWebTokens;

namespace PropertyDeals.Infrastructure.Authentication;

public static class JwtClaimNames
{
    public const string Subject = JwtRegisteredClaimNames.Sub;
    public const string Role = "role";
    public const string TokenId = JwtRegisteredClaimNames.Jti;
}
