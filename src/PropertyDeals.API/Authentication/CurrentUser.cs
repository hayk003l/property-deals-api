using System.Security.Claims;
using PropertyDeals.Application.Abstractions;
using PropertyDeals.Domain.Enums;
using PropertyDeals.Infrastructure.Authentication;

namespace PropertyDeals.API.Authentication;

public sealed class CurrentUser(IHttpContextAccessor httpContextAccessor) : ICurrentUser
{
    private ClaimsPrincipal Principal => httpContextAccessor.HttpContext?.User
        ?? throw new InvalidOperationException("There is no HTTP request");

    public int UserId => int.Parse(Claim(JwtClaimNames.Subject));

    public RolesEnum Role => Enum.Parse<RolesEnum>(Claim(JwtClaimNames.Role));

    private string Claim(string type) => Principal.FindFirstValue(type) ??
        throw new InvalidOperationException($"The current user has no {type} claim.");
}
