using MediatR;
using Microsoft.EntityFrameworkCore;
using PropertyDeals.Application.Abstractions;
using PropertyDeals.Application.Common.Exceptions;
using PropertyDeals.Domain.ValueObjects;

namespace PropertyDeals.Application.Auth.Commands.Login;

public sealed class LoginHandler(IAppDbContext dbContext,
    ITokenService tokenService,
    IPasswordHasher passwordHasher,
    TimeProvider timeProvider) : IRequestHandler<LoginCommand, AuthResponse>
{
    private static string? _dummyHash;

    public async Task<AuthResponse> Handle(LoginCommand request, CancellationToken cancellationToken)
    {
        var email = Email.Create(request.Email);
        var user = await dbContext.Users.SingleOrDefaultAsync(u => u.Email == email, cancellationToken);

        if (user is null)
        {
            _dummyHash ??= passwordHasher.Hash("timing_equalizer");
            passwordHasher.Verify(_dummyHash, request.Password);
            throw new UnauthorizedException("auth.invalid_credentials", "Invalid email or password.");
        }

        var utcNow = timeProvider.GetUtcNow().UtcDateTime;
        var verified = passwordHasher.Verify(user.PasswordHash, request.Password);

        if (verified == PasswordVerification.Failed)
        {
            throw new UnauthorizedException("auth.invalid_credentials", "Invalid email or password.");
        }
        else if (verified == PasswordVerification.SuccessRehashNeeded)
        {
            user.ChangePasswordHash(passwordHasher.Hash(request.Password), user.Id, utcNow);
        }

        var issued = AuthTokens.Issue(tokenService, dbContext, user.Id, user.Role, Guid.NewGuid(), utcNow);
        await dbContext.SaveChangesAsync(cancellationToken);

        return issued.Response;
    }
}
