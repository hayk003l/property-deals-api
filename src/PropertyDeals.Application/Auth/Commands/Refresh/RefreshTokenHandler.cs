using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PropertyDeals.Application.Abstractions;
using PropertyDeals.Application.Common.Exceptions;

namespace PropertyDeals.Application.Auth.Commands.Refresh;

public sealed class RefreshTokenHandler(IAppDbContext dbContext,
    ITokenService tokenService,
    TimeProvider timeProvider,
    ILogger<RefreshTokenHandler> logger) : IRequestHandler<RefreshTokenCommand, AuthResponse>
{
    public async Task<AuthResponse> Handle(RefreshTokenCommand request, CancellationToken cancellationToken)
    {
        var hash = tokenService.HashRefreshToken(request.RefreshToken);
        var stored = await dbContext.RefreshTokens.SingleOrDefaultAsync(r => r.TokenHash == hash, cancellationToken)
            ?? throw new UnauthorizedException("auth.invalid_refresh_token", "Invalid refresh token.");

        var utcNow = timeProvider.GetUtcNow().UtcDateTime;

        if (stored.RevokedOnUtc is not null)
        {
            var tokens = await dbContext.RefreshTokens
                .Where(r => r.FamilyId == stored.FamilyId && r.RevokedOnUtc == null)
                .ToListAsync(cancellationToken);
            tokens.ForEach(t => t.Revoke(utcNow));

            await dbContext.SaveChangesAsync(cancellationToken);
            logger.LogWarning("Refresh token reuse detected for user {UserId}, family {FamilyId}; family revoked.",
                stored.UserId, stored.FamilyId);

            throw new UnauthorizedException("auth.invalid_refresh_token", "Invalid refresh token.");
        }

        if (!stored.IsActive(utcNow))
        {
            throw new UnauthorizedException("auth.invalid_refresh_token", "Invalid refresh token.");
        }

        var user = await dbContext.Users.SingleOrDefaultAsync(u => u.Id == stored.UserId, cancellationToken)
            ?? throw new UnauthorizedException("auth.invalid_refresh_token", "Invalid refresh token.");

        var issued = AuthTokens.Issue(tokenService, dbContext, user.Id, user.Role, stored.FamilyId, utcNow);

        stored.Revoke(utcNow, issued.RefreshTokenHash);
        await dbContext.SaveChangesAsync(cancellationToken);

        return issued.Response;
    }
}
