using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PropertyDeals.Application.Abstractions;
using PropertyDeals.Domain.Enums;

namespace PropertyDeals.API.Authentication;

public sealed class DevHeaderAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IAppDbContext dbContext) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "DevHeader";
    public const string HeaderName = "X-User-Id";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(HeaderName, out var header))
        {
            return AuthenticateResult.NoResult();
        }
        if (!int.TryParse(header, out var userId))
        {
            return AuthenticateResult.Fail($"{HeaderName} must be an integer");
        }

        var userRole = await dbContext.Users
            .Where(u => u.Id == userId)
            .Select(u => (RolesEnum?)u.Role)
            .SingleOrDefaultAsync(Context.RequestAborted);

        if (userRole is null)
        {
            return AuthenticateResult.Fail("Unknown user.");
        }

        Claim[] claims =
        [
            new(ClaimTypes.NameIdentifier, userId.ToString()),
            new(ClaimTypes.Role, userRole.Value.ToString())
        ];

        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName));
        return AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName));
    }
}
