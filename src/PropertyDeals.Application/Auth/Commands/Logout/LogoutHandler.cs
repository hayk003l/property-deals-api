using MediatR;
using Microsoft.EntityFrameworkCore;
using PropertyDeals.Application.Abstractions;

namespace PropertyDeals.Application.Auth.Commands.Logout;

public sealed class LogoutHandler(IAppDbContext dbContext,
    ITokenService tokenService,
    TimeProvider timeProvider) : IRequestHandler<LogoutCommand>
{
    public async Task Handle(LogoutCommand request, CancellationToken cancellationToken)
    {
        var hash = tokenService.HashRefreshToken(request.RefreshToken);
        var stored = await dbContext.RefreshTokens.SingleOrDefaultAsync(r => r.TokenHash == hash, cancellationToken);

        if (stored is null)
        {
            return;
        }

        var utcNow = timeProvider.GetUtcNow().UtcDateTime;

        var familyTokens = await dbContext.RefreshTokens
            .Where(r => r.FamilyId == stored.FamilyId && r.RevokedOnUtc == null)
            .ToListAsync(cancellationToken);

        familyTokens.ForEach(t => t.Revoke(utcNow));

        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
